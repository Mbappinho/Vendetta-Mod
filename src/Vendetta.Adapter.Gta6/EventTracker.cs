using System;
using System.Collections.Generic;
using Vendetta.Core.Bridge;
using Vendetta.Core.Model;

namespace Vendetta.Adapter.Gta6;

/// <summary>
/// Turns successive snapshots into the core's game events: death, arrest, wanted level (an escape is the
/// stars turning red, which reads as 0), story content, character switch, deaths of the mod's peds, and the
/// end of each fight involving the player with how every fighter came out of it.
/// </summary>
public sealed class EventTracker
{
    /// <summary>The story flag stays on this long after the last sign of story content (no flicker).</summary>
    public const long StoryReleaseMilliseconds = 3000;

    /// <summary>A pursuit that ends this soon after a death or an arrest is not an escape.</summary>
    public const long DownGraceMilliseconds = 15000;

    /// <summary>A fight longer than this is explained in the log, then again at the same interval.</summary>
    public const long LongFightMilliseconds = 15000;

    private readonly Gta6Config _config;
    private readonly FactionMatcher _matcher;
    private readonly CharacterMap _characters;
    private readonly HashSet<uint> _storyScripts;
    private readonly HashSet<uint> _maskKits;
    private readonly Dictionary<long, Participant> _fighters = new Dictionary<long, Participant>();
    private readonly Dictionary<long, PedSnapshot> _previousPeds = new Dictionary<long, PedSnapshot>();
    private readonly Dictionary<long, string?> _factions = new Dictionary<long, string?>();
    private readonly Dictionary<long, PedSnapshot> _lastFighters = new Dictionary<long, PedSnapshot>();
    private readonly Dictionary<long, Vec3> _downPeds = new Dictionary<long, Vec3>();

    private bool _initialized;
    private bool _wasDead;
    private bool _wasArrested;
    private int _wanted;
    private int _peak;
    private long _lastDownMs = long.MinValue / 2;
    private long _lastStorySignMs;
    private bool _fight;
    private long _fightStartMs;
    private long _fightLastActiveMs;
    private long _lastFightReportMs = long.MinValue / 2;
    private bool _maskedAtFightStart;

    public EventTracker(Gta6Config config, FactionMatcher matcher, CharacterMap characters)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _matcher = matcher ?? throw new ArgumentNullException(nameof(matcher));
        _characters = characters ?? throw new ArgumentNullException(nameof(characters));
        _storyScripts = Gta6Config.Hashes(config.StoryScripts);
        _maskKits = Gta6Config.Hashes(config.MaskKits);
    }

    public bool StoryActive { get; private set; }

    public bool Masked { get; private set; }

    public ProtagonistSlot Character { get; private set; } = ProtagonistSlot.P1;

    public int WantedLevel => _wanted;

    public bool InFight => _fight;

    /// <summary>Lines for the log: what was seen for the first time (groups of fighters, scripts...).</summary>
    public List<string> Messages { get; } = new List<string>();

    /// <summary>The faction a game ped was given when it joined a fight (null: unknown), if it fought.</summary>
    public bool TryGetFaction(long pedId, out string? factionId) => _factions.TryGetValue(pedId, out factionId);

    /// <summary>
    /// How a fighter of the last finished fight was last seen. A survivor who ran off leaves the plugin's
    /// readings before the core looks at him, and must still be judged on what the fight showed of him.
    /// </summary>
    public PedSnapshot? LastSeenFighter(long pedId) => _lastFighters.TryGetValue(pedId, out PedSnapshot? ped) ? ped : null;

    /// <summary>Clears any in-progress fight state (called when a game save is loaded).</summary>
    public void ResetFight()
    {
        _fight = false;
        _fighters.Clear();
        _lastFighters.Clear();
        _downPeds.Clear();
        _lastFightReportMs = long.MinValue / 2;
    }

    public List<GameEvent> Process(WorldSnapshot s, GameClock clock)
    {
        if (s == null)
        {
            throw new ArgumentNullException(nameof(s));
        }

        var events = new List<GameEvent>();
        long now = s.RealMilliseconds;
        bool dead = s.Has(PlayerFlags.Dead);
        bool arrested = s.Has(PlayerFlags.Arrested);

        if (s.PlayerModel != 0 && s.Has(PlayerFlags.Playing) && !s.Has(PlayerFlags.Loading) && !s.Has(PlayerFlags.Switching))
        {
            ProtagonistSlot slot = _characters.SlotOf(s.PlayerModel);
            if (_initialized && slot != Character)
            {
                events.Add(new CharacterSwitched { At = clock, NewCharacter = slot });
            }

            Character = slot;
        }

        Messages.AddRange(_characters.Messages);
        _characters.Messages.Clear();

        if (s.Has(PlayerFlags.KitsRead))
        {
            bool masked = false;
            foreach (uint kit in s.Kits)
            {
                masked |= _maskKits.Contains(kit);
            }

            Masked = masked;
        }

        bool storySign = s.Has(PlayerFlags.ScriptedCamera) || s.Has(PlayerFlags.ScreenFaded) || s.Has(PlayerFlags.Loading)
            || s.Has(PlayerFlags.Switching) || !s.Has(PlayerFlags.Playing) || RunsStoryScript(s);
        if (storySign)
        {
            _lastStorySignMs = now;
        }

        bool story = storySign || (StoryActive && now - _lastStorySignMs < StoryReleaseMilliseconds);
        if (_initialized && story != StoryActive)
        {
            events.Add(new StoryContentChanged { At = clock, Active = story });
        }

        StoryActive = story;

        if (!_initialized)
        {
            _initialized = true;
            _wasDead = dead;
            _wasArrested = arrested;
            _wanted = s.WantedLevel;
            _peak = s.WantedLevel;
            RememberPeds(s);
            return events;
        }

        if (dead && !_wasDead)
        {
            var killer = new PedHandle(s.Killer > 0 ? s.Killer : 0);
            ResolveFight(s, clock, events, playerDied: true, killer);
            events.Add(new PlayerDied { At = clock, Responsible = killer });
            _lastDownMs = now;
        }

        if (arrested && !_wasArrested)
        {
            events.Add(new PlayerBusted { At = clock, Responsible = PedHandle.None });
            ResolveFight(s, clock, events, playerDied: false, PedHandle.None);
            _lastDownMs = now;
        }

        _wasDead = dead;
        _wasArrested = arrested;

        int level = Math.Max(0, s.WantedLevel);
        if (level != _wanted)
        {
            int old = _wanted;
            _peak = Math.Max(_peak, level);
            bool ended = level == 0 && old > 0;
            bool down = dead || arrested || now - _lastDownMs < DownGraceMilliseconds;
            events.Add(new WantedLevelChanged
            {
                At = clock,
                OldLevel = old,
                NewLevel = level,
                PeakLevel = _peak,
                Escaped = ended && !down,
            });
            _wanted = level;
            if (level == 0)
            {
                _peak = 0;
            }
        }

        TrackModDeaths(s, clock, events);
        if (!dead && !arrested)
        {
            TrackFight(s, clock, events);
        }

        RememberPeds(s);
        return events;
    }

    private bool RunsStoryScript(WorldSnapshot s)
    {
        if (_storyScripts.Count == 0)
        {
            return false;
        }

        foreach (uint script in s.Scripts)
        {
            if (_storyScripts.Contains(script))
            {
                return true;
            }
        }

        return false;
    }

    private void TrackModDeaths(WorldSnapshot s, GameClock clock, List<GameEvent> events)
    {
        foreach (PedSnapshot ped in s.Peds)
        {
            if (!ped.Has(PedFlags.Mod) || ped.IsAlive)
            {
                continue;
            }

            if (_previousPeds.TryGetValue(ped.Id, out PedSnapshot? before) && before.IsAlive)
            {
                events.Add(new PedDied
                {
                    At = clock,
                    Ped = new PedHandle(ped.Id),
                    Killer = new PedHandle(ped.Killer > 0 ? ped.Killer : 0),
                    Cause = DamageOf(ped.DeathCause),
                });
            }
        }
    }

    private void TrackFight(WorldSnapshot s, GameClock clock, List<GameEvent> events)
    {
        long now = s.RealMilliseconds;
        var seen = new HashSet<long>();
        foreach (PedSnapshot ped in s.Peds)
        {
            seen.Add(ped.Id);
            _previousPeds.TryGetValue(ped.Id, out PedSnapshot? before);
            bool hurt = before != null && ped.Health < before.Health - 0.01f;
            bool killedByPlayer = !ped.IsAlive && ped.Killer == WorldSnapshot.PlayerKiller && (before == null || before.IsAlive);
            bool newlyDamaged = ped.Has(PedFlags.Damaged) && (before == null || !before.Has(PedFlags.Damaged));
            if (_downPeds.TryGetValue(ped.Id, out Vec3 fellAt))
            {
                // Down at the end of an earlier fight: out of fights until it gets up and walks off, or dies.
                if (ped.IsAlive && Flat(ped.Position, fellAt) <= 2f)
                {
                    continue;
                }

                _downPeds.Remove(ped.Id);
                if (!ped.IsAlive)
                {
                    continue;
                }
            }

            bool down = _fighters.TryGetValue(ped.Id, out Participant? existing) && UpdateDown(existing, ped, now);
            bool active = !down && ((ped.IsAlive && ped.Has(PedFlags.InCombat)) || killedByPlayer || newlyDamaged
                || (hurt && existing != null));

            if (active)
            {
                if (!_fight)
                {
                    _fight = true;
                    _fightStartMs = now;
                    _maskedAtFightStart = Masked;
                }

                if (!_fighters.TryGetValue(ped.Id, out Participant? fighter))
                {
                    bool noWanted = s.WantedLevel == 0;
                    fighter = new Participant(ped.Id, noWanted);
                    _fighters[ped.Id] = fighter;
                    if (!ped.Has(PedFlags.Mod))
                    {
                        string? faction = _matcher.FactionOf(ped, noWanted);
                        _factions[ped.Id] = faction;
                        Messages.Add("fight: ped " + ped.Id + " group " + Gta6Config.FormatHash(ped.Group) + ", model "
                            + Gta6Config.FormatHash(ped.Model) + (ped.Has(PedFlags.Armed) ? ", armed" : string.Empty)
                            + (ped.Has(PedFlags.Mission) ? ", mission ped" : string.Empty)
                            + ", faction " + (faction ?? "none") + ", wanted " + s.WantedLevel);
                    }
                }

                fighter.LastActiveMs = now;
                fighter.Reason = ped.IsAlive && ped.Has(PedFlags.InCombat) ? "in combat"
                    : killedByPlayer ? "killed" : newlyDamaged ? "hurt" : "health dropping";
                _fightLastActiveMs = now;
            }

            if (_fighters.TryGetValue(ped.Id, out Participant? known))
            {
                known.Last = ped;
                known.Missing = false;
                known.SeenFleeing |= ped.IsAlive && ped.Has(PedFlags.Fleeing);
            }
        }

        foreach (Participant fighter in _fighters.Values)
        {
            if (!seen.Contains(fighter.Id))
            {
                fighter.Missing = true;
            }
        }

        if (!_fight)
        {
            return;
        }

        bool everyoneDone = true;
        foreach (Participant fighter in _fighters.Values)
        {
            if (!fighter.Missing && fighter.Last != null && fighter.Last.IsAlive && !fighter.Last.Has(PedFlags.Fleeing) && !fighter.Down)
            {
                everyoneDone = false;
            }
        }

        long quiet = now - _fightLastActiveMs;
        if (quiet >= _config.FightEndSeconds * 1000L || (everyoneDone && quiet >= 2000))
        {
            ResolveFight(s, clock, events, playerDied: false, PedHandle.None);
            return;
        }

        ExplainLongFight(s);
    }

    /// <summary>
    /// Whether a game ped of the fight is down: badly hurt and still in place for a while. GTA 6 leaves a ped it
    /// knocked down flagged "in combat" (and bleeding) as long as the player stays near, so without this the fight
    /// never ends. The mod's own peds are left to the encounter's rules (a rival ends dead or by surviving).
    /// </summary>
    private bool UpdateDown(Participant fighter, PedSnapshot ped, long now)
    {
        if (!ped.IsAlive || ped.Has(PedFlags.Mod) || ped.Health > _config.DownHealth)
        {
            fighter.StillSinceMs = -1;
            fighter.Down = false;
            return false;
        }

        if (fighter.StillSinceMs < 0 || Flat(ped.Position, fighter.StillAt) > 1f)
        {
            fighter.StillAt = ped.Position;
            fighter.StillSinceMs = now;
            fighter.Down = false;
            return false;
        }

        if (!fighter.Down && now - fighter.StillSinceMs >= _config.DownSeconds * 1000L)
        {
            fighter.Down = true;
            Messages.Add("fight: ped " + ped.Id + " down (health " + (int)Math.Round(Math.Max(0f, ped.Health) * 100.0)
                + "%, still for " + _config.DownSeconds + " s): out of the fight, alive");
        }

        return fighter.Down;
    }

    /// <summary>Distance on the ground: a ped that falls over drops a little without going anywhere.</summary>
    private static float Flat(Vec3 a, Vec3 b)
    {
        float dx = a.X - b.X;
        float dy = a.Y - b.Y;
        return (float)Math.Sqrt((dx * dx) + (dy * dy));
    }

    /// <summary>A fight that goes on: every 15 s, which peds keep it open and why.</summary>
    private void ExplainLongFight(WorldSnapshot s)
    {
        long now = s.RealMilliseconds;
        if (now - _fightStartMs < LongFightMilliseconds || now - _lastFightReportMs < LongFightMilliseconds)
        {
            return;
        }

        _lastFightReportMs = now;
        var keeping = new List<string>();
        foreach (Participant fighter in _fighters.Values)
        {
            if (now - fighter.LastActiveMs > 2000 || fighter.Last == null)
            {
                continue;
            }

            PedSnapshot last = fighter.Last;
            keeping.Add("ped " + fighter.Id + (last.Has(PedFlags.Mod) ? " (mod)" : string.Empty) + " " + fighter.Reason
                + ", health " + (int)Math.Round(Math.Max(0f, last.Health) * 100.0) + "%"
                + ", " + (int)Math.Round(last.Position.DistanceTo(s.Player)) + " m away"
                + (last.Has(PedFlags.Fleeing) ? ", fleeing" : string.Empty)
                + (last.Has(PedFlags.OnScreen) ? string.Empty : ", offscreen"));
        }

        Messages.Add("fight going on for " + ((now - _fightStartMs) / 1000) + " s, " + _fighters.Count + " peds: "
            + (keeping.Count > 0 ? "kept open by " + string.Join("; ", keeping) : "nobody active any more"));
    }

    private void ResolveFight(WorldSnapshot s, GameClock clock, List<GameEvent> events, bool playerDied, PedHandle killer)
    {
        if (!_fight && !playerDied)
        {
            return;
        }

        var fight = new CombatResolved
        {
            At = clock,
            PlayerDied = playerDied,
            Killer = killer,
            Protagonist = Character,
            PlayerWasMasked = _fight ? (_maskedAtFightStart && Masked) : Masked,
        };

        _lastFighters.Clear();
        var details = new List<string>();
        foreach (Participant fighter in _fighters.Values)
        {
            PedSnapshot? last = fighter.Last;
            if (last == null)
            {
                continue;
            }

            _lastFighters[fighter.Id] = last;

            CombatOutcome outcome;
            if (!last.IsAlive)
            {
                outcome = CombatOutcome.Dead;
            }
            else if (fighter.Down && !fighter.Missing)
            {
                outcome = CombatOutcome.Alive;
                _downPeds[fighter.Id] = fighter.StillAt;
            }
            else if (fighter.Missing || last.Has(PedFlags.Fleeing) || last.Position.DistanceTo(s.Player) > _config.FleeDistance)
            {
                outcome = CombatOutcome.Fled;
            }
            else
            {
                outcome = CombatOutcome.Alive;
            }

            float health = last.IsAlive ? Math.Max(0f, Math.Min(1f, last.Health)) : 0f;
            fight.Participants.Add(new CombatParticipant
            {
                Ped = new PedHandle(fighter.Id),
                Outcome = outcome,
                HealthRatio = health,
                WorstDamage = last.IsAlive ? DamageCause.Unknown : DamageOf(last.DeathCause),
            });
            details.Add("ped " + fighter.Id + " " + Describe(outcome, health) + (fighter.Missing ? " (lost from sight)" : string.Empty));
        }

        // A killer the fight did not see coming (shot from afar) still takes part.
        if (playerDied && !killer.IsNone && !_fighters.ContainsKey(killer.Value))
        {
            PedSnapshot? ped = s.Find(killer.Value);
            if (ped != null)
            {
                _factions[ped.Id] = ped.Has(PedFlags.Mod) ? null : _matcher.FactionOf(ped, s.WantedLevel == 0);
                fight.Participants.Add(new CombatParticipant
                {
                    Ped = killer,
                    Outcome = ped.IsAlive ? CombatOutcome.Alive : CombatOutcome.Dead,
                    HealthRatio = ped.IsAlive ? ped.Health : 0f,
                    WorstDamage = DamageCause.Unknown,
                });
            }
        }

        if (fight.Participants.Count > 0 || playerDied)
        {
            long durationSeconds = _fight ? Math.Max(0, (s.RealMilliseconds - _fightStartMs) / 1000) : 0;
            Messages.Add("fight over after " + durationSeconds + " s: " + fight.Participants.Count
                + " peds" + (playerDied ? ", player dead" : string.Empty) + (details.Count > 0 ? " (" + string.Join(", ", details) + ")" : string.Empty));
            events.Add(fight);
        }

        _fight = false;
        _fighters.Clear();
    }

    private static string Describe(CombatOutcome outcome, float health) => outcome switch
    {
        CombatOutcome.Dead => "dead",
        CombatOutcome.Fled => "fled at " + (int)Math.Round(health * 100.0) + "%",
        _ => "alive at " + (int)Math.Round(health * 100.0) + "%",
    };

    private void RememberPeds(WorldSnapshot s)
    {
        _previousPeds.Clear();
        foreach (PedSnapshot ped in s.Peds)
        {
            _previousPeds[ped.Id] = ped;
        }

        var gone = new List<long>();
        foreach (long id in _downPeds.Keys)
        {
            if (!_previousPeds.ContainsKey(id))
            {
                gone.Add(id);
            }
        }

        foreach (long id in gone)
        {
            _downPeds.Remove(id);
        }

        // Keep the factions of peds still around (genesis reads them right after a fight).
        if (_factions.Count > 512)
        {
            var keep = new HashSet<long>(_previousPeds.Keys);
            var drop = new List<long>();
            foreach (long id in _factions.Keys)
            {
                if (!keep.Contains(id))
                {
                    drop.Add(id);
                }
            }

            foreach (long id in drop)
            {
                _factions.Remove(id);
            }
        }
    }

    /// <summary>Weapon hashes of GTA 6 are not mapped yet: every injury is "unknown" for now.</summary>
    internal static DamageCause DamageOf(uint cause) => DamageCause.Unknown;

    private sealed class Participant
    {
        public Participant(long id, bool noWanted)
        {
            Id = id;
            NoWanted = noWanted;
        }

        public long Id { get; }

        public bool NoWanted { get; }

        public long LastActiveMs { get; set; }

        public PedSnapshot? Last { get; set; }

        public bool Missing { get; set; }

        public bool SeenFleeing { get; set; }

        /// <summary>Down: badly hurt and still (see <see cref="UpdateDown"/>).</summary>
        public bool Down { get; set; }

        /// <summary>Where the ped has stayed since <see cref="StillSinceMs"/> (-1: not watched).</summary>
        public Vec3 StillAt { get; set; }

        public long StillSinceMs { get; set; } = -1;

        /// <summary>Why the ped last kept the fight open: in combat, hurt, health dropping, killed.</summary>
        public string Reason { get; set; } = string.Empty;
    }
}
