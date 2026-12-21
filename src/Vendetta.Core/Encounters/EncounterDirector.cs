using System;
using System.Collections.Generic;
using System.Linq;
using Vendetta.Core.Bridge;
using Vendetta.Core.Data;
using Vendetta.Core.Dialogue;
using Vendetta.Core.Model;
using Vendetta.Core.Randomness;
using Vendetta.Core.Simulation;
using Vendetta.Core.World;

namespace Vendetta.Core.Encounters;

/// <summary>
/// Decides in real time when a rival comes back: gates, selection, spawn, follow-up,
/// resolution and cleanup. Never more than one encounter at a time.
/// </summary>
public sealed class EncounterDirector
{
    private const double MillisecondsPerMinute = 60_000.0;
    private const double HourMilliseconds = 60 * MillisecondsPerMinute;
    private const int MaxHiddenPeds = 32;

    private readonly GameData _data;
    private readonly BalanceSettings _balance;
    private readonly RivalRegistry _registry;
    private readonly RevengeDesire _desire;
    private readonly EncounterResolver _resolver;
    private readonly RivalCardBuilder _cards;
    private readonly RngSet _rng;

    private readonly List<long> _recentStarts = new List<long>();
    private readonly List<PedHandle> _formerRivalPeds = new List<PedHandle>();
    private long _sessionStart;
    private long? _lastEnd;
    private long _spawnBlockedUntil;

    public EncounterDirector(
        GameData data,
        BalanceSettings balance,
        RivalRegistry registry,
        RevengeDesire desire,
        EncounterResolver resolver,
        RivalCardBuilder cards,
        RngSet rng)
    {
        _data = data ?? throw new ArgumentNullException(nameof(data));
        _balance = balance ?? throw new ArgumentNullException(nameof(balance));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _desire = desire ?? throw new ArgumentNullException(nameof(desire));
        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        _cards = cards ?? throw new ArgumentNullException(nameof(cards));
        _rng = rng ?? throw new ArgumentNullException(nameof(rng));
    }

    /// <summary>The "encounters" subsystem of vendetta.ini.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>The "police rival" subsystem of vendetta.ini.</summary>
    public bool PoliceRivalEnabled { get; set; } = true;

    /// <summary>What rivals say (taunts.json), or null: they say nothing.</summary>
    public TauntDirector? Taunts { get; set; }

    public ActiveEncounter? Current { get; private set; }

    public DirectorDecision? LastDecision { get; private set; }

    /// <summary>Peds the mod has in the world right now.</summary>
    public int ModPedCount => Current?.PedCount ?? 0;

    private WorldState State => _registry.State;

    private Pcg32 Rng => _rng[RngStream.Director];

    /// <summary>
    /// A new play session (game loaded): the warm-up starts again and the real-time history is cleared.
    /// </summary>
    public void StartSession(long nowMilliseconds)
    {
        _sessionStart = nowMilliseconds;
        _lastEnd = null;
        _spawnBlockedUntil = 0;
        _recentStarts.Clear();
    }

    /// <summary>
    /// True for a ped that embodies or embodied a rival in this session. Genesis must ignore it,
    /// or a surviving rival would be turned into a second rival.
    /// </summary>
    public bool IsRivalPed(PedHandle ped) =>
        (Current != null && Current.RivalPed.Equals(ped)) || _formerRivalPeds.Contains(ped);

    /// <summary>Records a rival's ped so genesis ignores it even before its first encounter.</summary>
    public void RememberRivalPed(PedHandle ped)
    {
        if (ped.IsNone)
        {
            return;
        }

        _formerRivalPeds.Remove(ped);
        _formerRivalPeds.Add(ped);
        while (_formerRivalPeds.Count > MaxHiddenPeds)
        {
            _formerRivalPeds.RemoveAt(0);
        }
    }

    /// <summary>One evaluation: checks the gates in order, then picks and spawns a rival.</summary>
    public ActiveEncounter? Evaluate(IGameBridge bridge, GameClock now)
    {
        if (bridge == null)
        {
            throw new ArgumentNullException(nameof(bridge));
        }

        long ms = now.RealMilliseconds;
        var decision = new DirectorDecision { AtMilliseconds = ms };
        LastDecision = decision;
        PruneStarts(ms);

        DirectorGate gate = CheckGates(bridge, ms);
        if (gate != DirectorGate.None)
        {
            decision.BlockedBy = gate;
            return null;
        }

        ProtagonistSlot active = bridge.ActiveCharacter;
        bool masked = bridge.IsPlayerMasked;
        List<RevengeCandidate> candidates = Candidates(active, masked, now.Day, bridge.WantedLevel);
        decision.CandidateCount = candidates.Count;
        if (candidates.Count == 0)
        {
            decision.BlockedBy = DirectorGate.NoCandidate;
            return null;
        }

        RevengeCandidate chosen = Pick(candidates);
        Rival rival = chosen.Rival;
        ReturnKind kind = ChooseReturnKind(rival);

        Vec3? point = FindSpawnPoint(bridge, kind);
        if (!point.HasValue)
        {
            decision.BlockedBy = DirectorGate.NoSpawnPoint;
            decision.RivalId = rival.Id;
            _spawnBlockedUntil = ms + (long)(_balance.SpawnRetryDelayMinutes * MillisecondsPerMinute);
            return null;
        }

        SquadRequest request = BuildRequest(rival, kind, point.Value, bridge.PlayerPosition);
        SpawnedSquad? squad = bridge.SpawnSquad(request);
        if (squad == null || squad.Rival.IsNone)
        {
            decision.BlockedBy = DirectorGate.SpawnRefused;
            decision.RivalId = rival.Id;
            _spawnBlockedUntil = ms + (long)(_balance.SpawnRetryDelayMinutes * MillisecondsPerMinute);
            return null;
        }

        var encounter = new ActiveEncounter
        {
            RivalId = rival.Id,
            Kind = kind,
            Target = masked ? ProtagonistSlot.Masked : active,
            ActiveCharacter = active,
            TargetsOtherProtagonist = chosen.TargetsOtherProtagonist,
            Day = now.Day,
            Squad = squad.Handle,
            RivalPed = squad.Rival,
            Escort = squad.Escort.Where(p => !p.IsNone).Take(Math.Max(0, _balance.MaxModPeds - 1)).ToList(),
            StartedMilliseconds = ms,
            LastContactMilliseconds = ms,
            Grievance = TauntDirector.Grievance(rival)?.Clone(),
        };

        // An adapter that spawned more than asked: the extra peds go back at once.
        foreach (PedHandle extra in squad.Escort.Where(p => !p.IsNone && !encounter.Escort.Contains(p)))
        {
            bridge.Despawn(extra, onlyWhenOffscreen: true);
        }

        Current = encounter;
        _recentStarts.Add(ms);
        State.Director.Remember(rival.Id);
        decision.RivalId = rival.Id;
        decision.BlockedBy = DirectorGate.None;

        BehaviorKind behavior = kind == ReturnKind.Ambush ? BehaviorKind.Ambush : BehaviorKind.Hunt;
        bridge.MarkRival(encounter.RivalPed, _cards.Build(rival, now.Day));
        foreach (PedHandle ped in encounter.AllPeds())
        {
            bridge.AssignBehavior(ped, behavior, PedHandle.None);
        }

        bridge.Log(LogLevel.Info, "Encounter started: rival " + rival.Id + " (" + kind + ") for " + encounter.Target + ".");
        return encounter;
    }

    /// <summary>
    /// Follows the encounter in progress: contact, intro card, and the abandon rules
    /// (story content, too far, no contact, rival lost, pursuit over).
    /// </summary>
    public EncounterReport? Monitor(IGameBridge bridge, GameClock now)
    {
        ActiveEncounter? encounter = Current;
        if (encounter == null)
        {
            return null;
        }

        if (bridge.IsStoryContentActive)
        {
            return Abandon(bridge, AbandonReason.StoryContent, now);
        }

        PedInfo? info = bridge.Inspect(encounter.RivalPed);
        if (info == null)
        {
            return Abandon(bridge, AbandonReason.RivalLost, now);
        }

        if (!info.IsAlive)
        {
            Rival? dead = _registry.Find(encounter.RivalId);
            if (dead == null)
            {
                return Abandon(bridge, AbandonReason.RivalLost, now);
            }

            EncounterOutcome outcome = _resolver.RivalDied(dead, now.Day, encounter.Target, DamageCause.Unknown, null, null);
            return End(bridge, outcome, AbandonReason.None, now);
        }

        long ms = now.RealMilliseconds;
        float distance = info.Position.DistanceTo(bridge.PlayerPosition);
        if (distance <= _balance.ContactDistance)
        {
            encounter.ContactMade = true;
            encounter.LastContactMilliseconds = ms;
        }

        if (!encounter.IntroShown && distance <= IntroDistance(encounter.RivalId))
        {
            Rival? rival = _registry.Find(encounter.RivalId);
            if (rival != null)
            {
                bridge.ShowIntroCard(_cards.Build(rival, now.Day));
                TauntSituation? back = TauntDirector.ReturnSituation(encounter.Grievance);
                if (back.HasValue)
                {
                    Say(bridge, encounter, rival, back.Value, now.Day);
                }
            }

            encounter.IntroShown = true;
        }

        if (!encounter.HurtSaid && Taunts != null && info.HealthRatio < Taunts.HurtHealth)
        {
            encounter.HurtSaid = true;
            Rival? hurt = _registry.Find(encounter.RivalId);
            if (hurt != null)
            {
                Say(bridge, encounter, hurt, TauntSituation.BadlyHurt, now.Day);
            }
        }

        if (encounter.Kind == ReturnKind.Pursuit && bridge.WantedLevel == 0)
        {
            return Abandon(bridge, AbandonReason.PursuitEnded, now);
        }

        if (distance > _balance.AbandonDistance)
        {
            if (encounter.ContactMade)
            {
                Rival? rival = _registry.Find(encounter.RivalId);
                if (rival != null)
                {
                    EncounterOutcome outcome = _resolver.PlayerFled(rival, now.Day, encounter.Target);
                    return End(bridge, outcome, AbandonReason.None, now);
                }
            }

            return Abandon(bridge, AbandonReason.TooFar, now);
        }

        if (ms - encounter.LastContactMilliseconds > _balance.AbandonNoContactMinutes * MillisecondsPerMinute)
        {
            return Abandon(bridge, AbandonReason.NoContact, now);
        }

        return null;
    }

    /// <summary>A fight ended. Only resolves the encounter if the rival or his squad took part.</summary>
    public EncounterReport? OnCombatResolved(IGameBridge bridge, CombatResolved fight)
    {
        ActiveEncounter? encounter = Current;
        if (encounter == null || fight == null)
        {
            return null;
        }

        PedHandle rivalPed = encounter.RivalPed;
        CombatParticipant? participant = fight.Participants.FirstOrDefault(p => p.Ped.Equals(rivalPed));
        bool squadKilledPlayer = fight.PlayerDied && encounter.Contains(fight.Killer);
        if (participant == null && !squadKilledPlayer)
        {
            return null;
        }

        Rival? rival = _registry.Find(encounter.RivalId);
        if (rival == null)
        {
            return Abandon(bridge, AbandonReason.RivalLost, fight.At);
        }

        int day = fight.At.Day;
        ProtagonistSlot target = fight.PlayerWasMasked ? ProtagonistSlot.Masked : encounter.Target;
        encounter.ContactMade = true;

        EncounterOutcome outcome;
        if (participant != null && participant.Outcome == CombatOutcome.Dead)
        {
            outcome = _resolver.RivalDied(rival, day, target, participant.WorstDamage, fight.Zone, fight.WeaponCategory, fight.Street);
        }
        else if (squadKilledPlayer)
        {
            outcome = _resolver.RivalKilledPlayer(rival, day, target, fight.Zone, fight.WeaponCategory, fight.Street);
        }
        else
        {
            outcome = _resolver.RivalSurvived(rival, day, target, participant!, fight.Zone, fight.WeaponCategory, fight.Street);
        }

        return End(bridge, outcome, AbandonReason.None, fight.At);
    }

    /// <summary>The rival's ped died: resolved at once, the unkillable may still cheat death.</summary>
    public EncounterReport? OnPedDied(IGameBridge bridge, PedDied death)
    {
        ActiveEncounter? encounter = Current;
        if (encounter == null || death == null || !death.Ped.Equals(encounter.RivalPed))
        {
            return null;
        }

        Rival? rival = _registry.Find(encounter.RivalId);
        if (rival == null)
        {
            return Abandon(bridge, AbandonReason.RivalLost, death.At);
        }

        encounter.ContactMade = true;
        EncounterOutcome outcome = _resolver.RivalDied(rival, death.At.Day, encounter.Target, death.Cause, null, null);
        return End(bridge, outcome, AbandonReason.None, death.At);
    }

    /// <summary>
    /// The player died or was arrested. The squad that killed him wins; a police rival
    /// leading the pursuit gets the arrest. Anything else cancels the encounter.
    /// </summary>
    public EncounterReport? OnPlayerDown(IGameBridge bridge, PedHandle responsible, bool busted, GameClock at)
    {
        ActiveEncounter? encounter = Current;
        if (encounter == null)
        {
            return null;
        }

        Rival? rival = _registry.Find(encounter.RivalId);
        if (rival == null)
        {
            return Abandon(bridge, AbandonReason.RivalLost, at);
        }

        if (busted && encounter.Kind == ReturnKind.Pursuit)
        {
            encounter.ContactMade = true;
            return End(bridge, _resolver.RivalArrestedPlayer(rival, at.Day, encounter.Target), AbandonReason.None, at);
        }

        if (!busted && encounter.Contains(responsible))
        {
            encounter.ContactMade = true;
            return End(bridge, _resolver.RivalKilledPlayer(rival, at.Day, encounter.Target, null, null), AbandonReason.None, at);
        }

        return Abandon(bridge, AbandonReason.PlayerDown, at);
    }

    /// <summary>The player escaped a pursuit led by the police rival.</summary>
    public EncounterReport? OnWantedLevelChanged(IGameBridge bridge, WantedLevelChanged change)
    {
        ActiveEncounter? encounter = Current;
        if (encounter == null || change == null || encounter.Kind != ReturnKind.Pursuit || change.NewLevel != 0 || !change.Escaped)
        {
            // An arrest or a death is reported by its own event; Monitor closes what is left.
            return null;
        }

        Rival? rival = _registry.Find(encounter.RivalId);
        if (rival == null)
        {
            return Abandon(bridge, AbandonReason.RivalLost, change.At);
        }

        EncounterOutcome outcome = _resolver.PlayerEscaped(rival, change.At.Day, encounter.Target, change.PeakLevel);
        return End(bridge, outcome, AbandonReason.None, change.At);
    }

    /// <summary>Cancels the encounter in progress: no gain, no loss, half cooldown.</summary>
    public EncounterReport? Abandon(IGameBridge bridge, AbandonReason reason, GameClock now)
    {
        ActiveEncounter? encounter = Current;
        if (encounter == null)
        {
            return null;
        }

        Rival? rival = _registry.Find(encounter.RivalId);
        if (rival != null)
        {
            _resolver.Abandoned(rival, now.Day);
        }

        return End(bridge, EncounterOutcome.Abandoned, reason, now);
    }

    private EncounterReport End(IGameBridge bridge, EncounterOutcome outcome, AbandonReason reason, GameClock now)
    {
        ActiveEncounter encounter = Current!;
        Current = null;

        Rival? rival = _registry.Find(encounter.RivalId);
        TauntSituation? last = LastWords(outcome);
        if (rival != null && last.HasValue && !bridge.IsStoryContentActive)
        {
            Say(bridge, encounter, rival, last.Value, now.Day);
        }

        if (rival != null && rival.IsAlive && encounter.ContactMade && outcome != EncounterOutcome.Abandoned)
        {
            _resolver.RevealTrait(rival);
        }

        int released = 0;
        foreach (PedHandle ped in encounter.AllPeds())
        {
            if (bridge.Inspect(ped) != null)
            {
                bridge.Despawn(ped, onlyWhenOffscreen: true);
            }

            released++;
        }

        RememberRivalPed(encounter.RivalPed);

        _lastEnd = now.RealMilliseconds;
        var report = new EncounterReport
        {
            RivalId = encounter.RivalId,
            Kind = encounter.Kind,
            Target = encounter.Target,
            Outcome = outcome,
            AbandonReason = reason,
            Day = now.Day,
            StartedMilliseconds = encounter.StartedMilliseconds,
            EndedMilliseconds = now.RealMilliseconds,
            ContactMade = encounter.ContactMade,
            PedsReleased = released,
            Orphans = ModPedCount,
        };
        bridge.Log(LogLevel.Info, "Encounter ended: rival " + report.RivalId + ", " + outcome
            + (reason == AbandonReason.None ? string.Empty : " (" + reason + ")") + ", orphans " + report.Orphans + ".");
        return report;
    }

    private static TauntSituation? LastWords(EncounterOutcome outcome) => outcome switch
    {
        EncounterOutcome.RivalFled => TauntSituation.Flees,
        EncounterOutcome.RivalKilledPlayer => TauntSituation.KillsPlayer,
        EncounterOutcome.RivalKilled => TauntSituation.Dies,
        EncounterOutcome.RivalCheatedDeath => TauntSituation.Dies,
        _ => null,
    };

    /// <summary>The rival says his line for the moment; it speaks of what the player did to him before this encounter.</summary>
    private void Say(IGameBridge bridge, ActiveEncounter encounter, Rival rival, TauntSituation situation, int day)
    {
        Taunts?.Say(bridge, rival, situation, encounter.Grievance, day, State.Director);
    }

    /// <summary>
    /// How many rivals the director could pick right now if every gate were open
    /// (the simulator uses it for the "no desert" invariant).
    /// </summary>
    public int EligibleCount(ProtagonistSlot activeCharacter, bool masked, int day, int wantedLevel) =>
        _desire.Queue(_registry.Living, activeCharacter, masked, day).Count(c => Allowed(c.Rival, wantedLevel) && !Overused(c.Rival));

    private DirectorGate CheckGates(IGameBridge bridge, long ms)
    {
        if (!Enabled)
        {
            return DirectorGate.Disabled;
        }

        if (Current != null)
        {
            return DirectorGate.Busy;
        }

        if (bridge.IsStoryContentActive)
        {
            return DirectorGate.Story;
        }

        if (ms - _sessionStart < _balance.WarmupMinutes * MillisecondsPerMinute)
        {
            return DirectorGate.Warmup;
        }

        if (_lastEnd.HasValue && ms - _lastEnd.Value < _balance.GlobalCooldownMinutes * MillisecondsPerMinute)
        {
            return DirectorGate.Cooldown;
        }

        if (_recentStarts.Count >= _balance.MaxEncountersPerHour)
        {
            return DirectorGate.HourlyBudget;
        }

        PlayerTravelMode travel = bridge.PlayerTravel;
        if (bridge.IsPlayerInSafeArea || (travel != PlayerTravelMode.OnFoot && travel != PlayerTravelMode.LandVehicle))
        {
            return DirectorGate.Location;
        }

        if (ms < _spawnBlockedUntil)
        {
            return DirectorGate.SpawnDelay;
        }

        return DirectorGate.None;
    }

    private void PruneStarts(long ms)
    {
        _recentStarts.RemoveAll(t => ms - t >= HourMilliseconds);
    }

    /// <summary>
    /// Rivals who want the active protagonist (or the masked player), filtered by the wanted level
    /// (no gang ambush from 3 stars, a police rival only during a pursuit), by the boss rule and by variety.
    /// The rival of the last encounter is left out when someone else is available.
    /// </summary>
    private List<RevengeCandidate> Candidates(ProtagonistSlot active, bool masked, int day, int wantedLevel)
    {
        List<RevengeCandidate> queue = _desire.Queue(_registry.Living, active, masked, day)
            .Where(c => Allowed(c.Rival, wantedLevel) && !Overused(c.Rival))
            .ToList();

        if (queue.Count > 1)
        {
            int last = State.Director.LastRivalId;
            queue.RemoveAll(c => c.Rival.Id == last);
        }

        return queue;
    }

    /// <summary>Too present among the last encounters: he lets the others have their turn.</summary>
    private bool Overused(Rival rival) =>
        State.Director.RecentRivalIds.Count(id => id == rival.Id) >= _balance.MaxRecentAppearances;

    private bool Allowed(Rival rival, int wantedLevel)
    {
        FactionDefinition? faction = _data.Faction(rival.FactionId);
        if (faction == null)
        {
            return false;
        }

        if (faction.Kind == RivalKind.Police)
        {
            return PoliceRivalEnabled && wantedLevel >= _balance.PoliceRivalMinWantedLevel;
        }

        if (wantedLevel >= _balance.GangBlockedFromWantedLevel)
        {
            return false;
        }

        bool isBoss = faction.Ranks.Count >= 2 && rival.Rank == faction.Ranks.Count;
        return !isBoss || State.FactionStateFor(faction.Id).LieutenantsDefeated > 0;
    }

    private RevengeCandidate Pick(List<RevengeCandidate> candidates)
    {
        List<int> recent = State.Director.RecentRivalIds;
        int window = Math.Max(0, _balance.RecentEncounterWindow);
        List<int> lastOnes = recent.Skip(Math.Max(0, recent.Count - window)).ToList();

        var weights = new List<double>(candidates.Count);
        foreach (RevengeCandidate candidate in candidates)
        {
            int seen = lastOnes.Count(id => id == candidate.Rival.Id);
            weights.Add(candidate.Desire * Math.Pow(_balance.RecentEncounterPenalty, seen));
        }

        int index = Rng.PickWeighted(weights);
        return candidates[index < 0 ? 0 : index];
    }

    private ReturnKind ChooseReturnKind(Rival rival)
    {
        if (rival.Kind == RivalKind.Police)
        {
            return ReturnKind.Pursuit;
        }

        double ambush = 1.0;
        double hunt = 1.0;
        foreach (string traitId in rival.Traits)
        {
            TraitEffects? effects = _data.Trait(traitId)?.Effects;
            if (effects == null)
            {
                continue;
            }

            if (effects.ReturnWeights.TryGetValue("ambush", out double a))
            {
                ambush *= a;
            }

            if (effects.ReturnWeights.TryGetValue("hunt", out double h))
            {
                hunt *= h;
            }
        }

        return Rng.PickWeighted(new[] { ambush, hunt }) == 1 ? ReturnKind.Hunt : ReturnKind.Ambush;
    }

    private Vec3? FindSpawnPoint(IGameBridge bridge, ReturnKind kind)
    {
        float min = kind == ReturnKind.Ambush ? _balance.MinSpawnDistance : Math.Max(_balance.MinSpawnDistance, _balance.HuntMinDistance);
        float max = kind == ReturnKind.Ambush ? _balance.AmbushMaxDistance : _balance.HuntMaxDistance;
        Vec3 player = bridge.PlayerPosition;
        for (int attempt = 0; attempt < Math.Max(1, _balance.SpawnRetryLimit); attempt++)
        {
            Vec3? point = bridge.FindSpawnPoint(player, min, max);
            if (point.HasValue && point.Value.DistanceTo(player) >= _balance.MinSpawnDistance && bridge.IsSafeToSpawn(point.Value))
            {
                return point;
            }
        }

        return null;
    }

    private SquadRequest BuildRequest(Rival rival, ReturnKind kind, Vec3 position, Vec3 player)
    {
        FactionDefinition faction = _data.Faction(rival.FactionId)!;
        RankDefinition rank = faction.RankAt(Math.Max(1, Math.Min(faction.Ranks.Count, rival.Rank)));

        int escort = Rng.NextInt(rank.EscortMin, rank.EscortMax + 1);
        double accuracy = 0.0;
        bool paranoid = false;
        foreach (string traitId in rival.Traits)
        {
            TraitEffects? effects = _data.Trait(traitId)?.Effects;
            if (effects == null)
            {
                continue;
            }

            escort += effects.ExtraBodyguards;
            paranoid |= effects.ExtraBodyguards > 0;
            accuracy += effects.AccuracyBonus;
        }

        if (paranoid)
        {
            escort = Math.Max(1, escort);
        }

        escort = Math.Max(0, Math.Min(escort, _balance.MaxModPeds - 1));

        return new SquadRequest
        {
            RivalId = rival.Id,
            FactionId = rival.FactionId,
            RivalAppearance = rival.Appearance,
            Power = _registry.PowerOf(rival),
            EscortCount = escort,
            WithVehicle = rank.WithVehicle || kind == ReturnKind.Pursuit,
            FleeHealthRatio = FleeHealthRatioOf(rival),
            AccuracyBonus = Math.Min(1.0, accuracy),
            Position = position,
            Heading = HeadingToward(position, player),
            WeaponCategories = faction.PreferredWeapons.ToList(),
        };
    }

    /// <summary>
    /// Health ratio under which the rival runs: the most fearful of his traits that sets one
    /// (fear of fire beats a hothead's pride), otherwise <see cref="BalanceSettings.DefaultFleeHealthRatio"/>.
    /// Null when he fights to the death.
    /// </summary>
    public double? FleeHealthRatioOf(Rival rival)
    {
        if (rival == null)
        {
            throw new ArgumentNullException(nameof(rival));
        }

        double? flee = null;
        foreach (string traitId in rival.Traits)
        {
            double? ratio = _data.Trait(traitId)?.Effects.FleeHealthRatio;
            if (ratio.HasValue)
            {
                flee = flee.HasValue ? Math.Max(flee.Value, ratio.Value) : ratio.Value;
            }
        }

        double result = flee ?? _balance.DefaultFleeHealthRatio;
        return result > 0.0 ? result : (double?)null;
    }

    private float IntroDistance(int rivalId)
    {
        float distance = _balance.IntroCardDistance;
        Rival? rival = _registry.Find(rivalId);
        if (rival != null)
        {
            foreach (string traitId in rival.Traits)
            {
                float early = _data.Trait(traitId)?.Effects.EarlyTauntDistance ?? 0f;
                distance = Math.Max(distance, early);
            }
        }

        return distance;
    }

    /// <summary>Game heading in degrees: 0 = north (+Y), 90 = west (-X).</summary>
    internal static float HeadingToward(Vec3 from, Vec3 to)
    {
        double degrees = Math.Atan2(-(to.X - from.X), to.Y - from.Y) * 180.0 / Math.PI;
        return (float)(degrees < 0 ? degrees + 360.0 : degrees);
    }
}
