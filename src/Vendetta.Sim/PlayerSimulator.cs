using System;
using System.Collections.Generic;
using System.Linq;
using Vendetta.Core.Bridge;
using Vendetta.Core.Data;
using Vendetta.Core.Encounters;
using Vendetta.Core.Engine;
using Vendetta.Core.Model;
using Vendetta.Core.Randomness;

namespace Vendetta.Sim;

/// <summary>
/// Plays the game according to a profile: missions, street fights, pursuits, character switches,
/// and how the player reacts when a rival shows up. Everything is drawn from its own stream.
/// </summary>
public sealed class PlayerSimulator
{
    private const double MsPerHour = 3_600_000.0;
    private const double MsPerMinute = 60_000.0;
    private const double MeanStoryMinutes = 20.0;
    private const double ContextEveryMinutes = 10.0;
    private const float FightDistance = 40f;

    private static readonly DamageCause[] Damages =
    {
        DamageCause.Bullet, DamageCause.Bullet, DamageCause.Bullet, DamageCause.Bullet,
        DamageCause.Blade, DamageCause.Fire, DamageCause.Explosion, DamageCause.Vehicle, DamageCause.Melee,
    };

    private readonly PlayerProfile _profile;
    private readonly SimGameBridge _bridge;
    private readonly VendettaEngine _engine;
    private readonly Pcg32 _rng;
    private readonly List<string> _gangs;
    private readonly List<PedHandle> _leaving = new List<PedHandle>();

    private long _nextStoryToggle;
    private long _nextContext;
    private long _downUntil = -1;
    private bool _safeArea;
    private long _wantedEnd = -1;
    private int _wantedPeak;

    private PedHandle _trackedRival;
    private bool _fleeing;
    private bool _fled;
    private long _fightAt = -1;
    private bool _copChecked;

    public PlayerSimulator(PlayerProfile profile, SimGameBridge bridge, VendettaEngine engine, Pcg32 rng)
    {
        _profile = profile ?? throw new ArgumentNullException(nameof(profile));
        _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _rng = rng ?? throw new ArgumentNullException(nameof(rng));
        _gangs = engine.Data.Gangs.Select(g => g.Id).ToList();
        _nextStoryToggle = (long)(Exponential(FreeMeanMinutes) * MsPerMinute);
    }

    /// <summary>Free play right now: no mission, no hospital or cell.</summary>
    public bool IsFreePlay => !_bridge.IsStoryContentActive && _bridge.RealMilliseconds >= _downUntil;

    public int StreetFights { get; private set; }

    public int PlayerDeaths { get; private set; }

    public int Arrests { get; private set; }

    public int Pursuits { get; private set; }

    private double FreeMeanMinutes => MeanStoryMinutes * (1.0 - _profile.StoryShare) / Math.Max(0.01, _profile.StoryShare);

    /// <summary>Peds of the previous street fight leave once the engine has looked at them.</summary>
    public void BeforeStep()
    {
        foreach (PedHandle ped in _leaving)
        {
            _bridge.Remove(ped);
        }

        _leaving.Clear();
    }

    public void Step(long dtMs)
    {
        long now = _bridge.RealMilliseconds;
        if (now < _downUntil)
        {
            _bridge.IsPlayerInSafeArea = true;
            return;
        }

        _bridge.IsPlayerInSafeArea = _safeArea;

        if (now >= _nextStoryToggle && _wantedEnd < 0)
        {
            bool story = !_bridge.IsStoryContentActive;
            _bridge.IsStoryContentActive = story;
            _bridge.Push(new StoryContentChanged { Active = story });
            double mean = story ? MeanStoryMinutes : FreeMeanMinutes;
            _nextStoryToggle = now + (long)(Math.Max(1.0, Exponential(mean)) * MsPerMinute);
        }

        if (_bridge.IsStoryContentActive)
        {
            return;
        }

        if (now >= _nextContext)
        {
            _nextContext = now + (long)(ContextEveryMinutes * MsPerMinute);
            ChangeContext();
        }

        if (_wantedEnd >= 0)
        {
            if (now >= _wantedEnd)
            {
                EndPursuit();
            }
        }
        else if (Happens(_profile.Wanted3PerHour, dtMs))
        {
            StartPursuit(_rng.NextInt(3, 6));
        }
        else if (Happens(_profile.Wanted2PerHour, dtMs))
        {
            StartPursuit(2);
        }

        if (_wantedEnd < 0 && _engine.Director.Current == null && Happens(_profile.GangFightsPerHour, dtMs))
        {
            StreetFight();
        }

        FollowEncounter(dtMs);
    }

    private void ChangeContext()
    {
        ProtagonistSlot character = _rng.Chance(_profile.P1Share) ? ProtagonistSlot.P1 : ProtagonistSlot.P2;
        if (character != _bridge.ActiveCharacter)
        {
            _bridge.ActiveCharacter = character;
            _bridge.Push(new CharacterSwitched { NewCharacter = character });
        }

        _bridge.IsPlayerMasked = _rng.Chance(_profile.MaskShare);
        _safeArea = _rng.Chance(0.1);
        _bridge.IsPlayerInSafeArea = _safeArea;
        _bridge.PlayerTravel = _rng.Chance(0.05) ? PlayerTravelMode.Boat : (_rng.Chance(0.4) ? PlayerTravelMode.LandVehicle : PlayerTravelMode.OnFoot);
    }

    private void StartPursuit(int level)
    {
        Pursuits++;
        _wantedPeak = level;
        _wantedEnd = _bridge.RealMilliseconds + (long)((2.0 + (_rng.NextDouble() * 4.0)) * MsPerMinute);
        _bridge.Push(new WantedLevelChanged { OldLevel = 0, NewLevel = level });
        _bridge.WantedLevel = level;
    }

    private void EndPursuit()
    {
        int peak = _wantedPeak;
        _wantedEnd = -1;
        _bridge.WantedLevel = 0;
        if (_rng.Chance(_profile.EscapeChance))
        {
            _bridge.Push(new WantedLevelChanged { OldLevel = peak, NewLevel = 0, PeakLevel = peak, Escaped = true });
            return;
        }

        ActiveEncounter? encounter = _engine.Director.Current;
        PedHandle responsible = encounter != null && encounter.Kind == ReturnKind.Pursuit ? encounter.RivalPed : PedHandle.None;
        if (_rng.Chance(0.5))
        {
            Arrests++;
            _bridge.Push(new PlayerBusted { Responsible = responsible });
        }
        else
        {
            PlayerDeaths++;
            _bridge.Push(new PlayerDied { Responsible = responsible });
        }

        _bridge.Push(new WantedLevelChanged { OldLevel = peak, NewLevel = 0, PeakLevel = peak, Escaped = false });
        GoDown();
    }

    private void StreetFight()
    {
        StreetFights++;
        string gang = _gangs[_rng.NextInt(_gangs.Count)];
        int enemies = _rng.NextInt(2, 6);
        var fight = new CombatResolved
        {
            Protagonist = _bridge.ActiveCharacter,
            PlayerWasMasked = _bridge.IsPlayerMasked,
            WeaponCategory = "pistol",
        };

        var alive = new List<PedHandle>();
        var all = new List<PedHandle>();
        for (int i = 0; i < enemies; i++)
        {
            PedHandle ped = _bridge.AddGamePed(gang, 20f);
            all.Add(ped);
            _leaving.Add(ped);
            fight.Participants.Add(Participant(ped, _profile.KillShare, alive));
        }

        if (_rng.Chance(_profile.PlayerDeathChance))
        {
            List<PedHandle> killers = alive.Count > 0 ? alive : all;
            fight.PlayerDied = true;
            fight.Killer = killers[_rng.NextInt(killers.Count)];
        }

        _bridge.Push(fight);
        if (fight.PlayerDied)
        {
            PlayerDeaths++;
            _bridge.Push(new PlayerDied { Responsible = fight.Killer });
            GoDown();
        }
    }

    /// <summary>The rival's squad closes in; the player runs away, fights, or the pursuit decides.</summary>
    private void FollowEncounter(long dtMs)
    {
        ActiveEncounter? encounter = _engine.Director.Current;
        if (encounter == null)
        {
            _trackedRival = PedHandle.None;
            return;
        }

        if (!encounter.RivalPed.Equals(_trackedRival))
        {
            _trackedRival = encounter.RivalPed;
            _fleeing = _rng.Chance(_profile.FleeChance);
            _fled = false;
            _fightAt = -1;
            _copChecked = false;
        }

        float speed = encounter.Kind == ReturnKind.Ambush ? 3f : 6f;
        float step = speed * dtMs / 1000f;
        List<SimPed> squad = encounter.AllPeds().Select(p => _bridge.Find(p)).Where(p => p != null).Select(p => p!).ToList();
        SimPed? rival = _bridge.Find(encounter.RivalPed);
        if (rival == null)
        {
            return;
        }

        if (_fled)
        {
            // The player ran: the squad is soon far behind him.
            foreach (SimPed ped in squad)
            {
                ped.Distance = Math.Max(ped.Distance, 520f) + (8f * dtMs / 1000f);
            }

            return;
        }

        foreach (SimPed ped in squad)
        {
            ped.Distance = Math.Max(5f, ped.Distance - step);
        }

        if (rival.Distance > 100f)
        {
            return;
        }

        if (_fleeing)
        {
            // The rival sees him this step; by the next one he is gone.
            _fled = true;
            return;
        }

        if (encounter.Kind == ReturnKind.Pursuit)
        {
            if (!_copChecked)
            {
                _copChecked = true;
                if (_rng.Chance(0.15 * _profile.KillShare))
                {
                    _bridge.Push(new CombatResolved
                    {
                        Protagonist = _bridge.ActiveCharacter,
                        PlayerWasMasked = _bridge.IsPlayerMasked,
                        Participants = new List<CombatParticipant> { new CombatParticipant { Ped = encounter.RivalPed, Outcome = CombatOutcome.Dead, WorstDamage = DamageCause.Bullet } },
                    });
                }
            }

            return;
        }

        if (rival.Distance > FightDistance)
        {
            return;
        }

        if (_fightAt < 0)
        {
            _fightAt = _bridge.RealMilliseconds + (long)((30.0 + (_rng.NextDouble() * 90.0)) * 1000.0);
            return;
        }

        if (_bridge.RealMilliseconds >= _fightAt)
        {
            RivalFight(encounter);
            _fightAt = long.MaxValue;
        }
    }

    private void RivalFight(ActiveEncounter encounter)
    {
        Rival? rival = _engine.Registry.Find(encounter.RivalId);
        int power = rival != null ? _engine.Registry.PowerOf(rival) : 5;
        // A rival who runs under a health threshold often breaks off before the player can finish him.
        double flee = rival != null ? _engine.Director.FleeHealthRatioOf(rival) ?? 0.0 : 0.0;

        double killRival = _profile.KillShare * Math.Max(0.2, 1.0 - (power / 30.0)) * (1.0 - flee);
        double playerDies = _profile.PlayerDeathChance * (1.0 + (power / 8.0));

        var fight = new CombatResolved
        {
            Protagonist = _bridge.ActiveCharacter,
            PlayerWasMasked = _bridge.IsPlayerMasked,
            WeaponCategory = "rifle",
        };
        var alive = new List<PedHandle>();
        fight.Participants.Add(Participant(encounter.RivalPed, killRival, alive));
        foreach (PedHandle ped in encounter.Escort)
        {
            fight.Participants.Add(Participant(ped, _profile.KillShare, alive));
        }

        if (_rng.Chance(playerDies))
        {
            List<PedHandle> killers = alive.Count > 0 ? alive : encounter.AllPeds().ToList();
            fight.PlayerDied = true;
            fight.Killer = killers[_rng.NextInt(killers.Count)];
        }

        _bridge.Push(fight);
        if (fight.PlayerDied)
        {
            PlayerDeaths++;
            _bridge.Push(new PlayerDied { Responsible = fight.Killer });
            GoDown();
        }
    }

    private CombatParticipant Participant(PedHandle ped, double killChance, List<PedHandle> alive)
    {
        if (_rng.Chance(killChance))
        {
            return new CombatParticipant { Ped = ped, Outcome = CombatOutcome.Dead, HealthRatio = 0f, WorstDamage = Damage() };
        }

        alive.Add(ped);
        return new CombatParticipant
        {
            Ped = ped,
            Outcome = _rng.Chance(0.5) ? CombatOutcome.Fled : CombatOutcome.Alive,
            HealthRatio = 0.05f + ((float)_rng.NextDouble() * 0.9f),
            WorstDamage = Damage(),
        };
    }

    private DamageCause Damage() => Damages[_rng.NextInt(Damages.Length)];

    /// <summary>Hospital or cell for a minute or two; a pursuit in progress ends there.</summary>
    private void GoDown()
    {
        _downUntil = _bridge.RealMilliseconds + (long)((1.0 + _rng.NextDouble()) * MsPerMinute);
        _bridge.IsPlayerInSafeArea = true;
        if (_wantedEnd >= 0)
        {
            _bridge.Push(new WantedLevelChanged { OldLevel = _wantedPeak, NewLevel = 0, PeakLevel = _wantedPeak, Escaped = false });
            _bridge.WantedLevel = 0;
            _wantedEnd = -1;
        }
    }

    private bool Happens(double perHour, long dtMs) => _rng.Chance(perHour * dtMs / MsPerHour);

    private double Exponential(double mean) => -mean * Math.Log(1.0 - _rng.NextDouble());
}
