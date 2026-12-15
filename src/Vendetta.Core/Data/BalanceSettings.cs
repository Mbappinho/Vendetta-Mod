namespace Vendetta.Core.Data;

/// <summary>
/// Every tunable number of the design document, with its default value.
/// balance.json overrides them per preset (intense, normal, light).
/// </summary>
public sealed class BalanceSettings
{
    // Time
    public double RealMinutesPerGameDay { get; set; } = 144.0;

    /// <summary>
    /// Game minutes in one day of the mod's calendar (cooldowns, convalescence, oubli, ticks...).
    /// 480 = 8 game hours, about 48 real minutes with a 144-minute game day: the real-time rhythm
    /// the balance was tuned for. The adapter counts the mod's days with it.
    /// </summary>
    public int GameMinutesPerSimDay { get; set; } = 480;

    // Genesis
    public double SurvivorChance { get; set; } = 0.6;

    public double SurvivorHealthThreshold { get; set; } = 0.6;

    public double PlayerKillerChance { get; set; } = 1.0;

    public double EscapeChance { get; set; } = 0.6;

    public int EscapeMinWantedLevel { get; set; } = 3;

    public int MaxGenesisPerEncounter { get; set; } = 1;

    public int MaxGenesisPerDay { get; set; } = 3;

    /// <summary>Length in days of the sliding window of <see cref="MaxGenesisPerWindow"/>.</summary>
    public int GenesisWindowDays { get; set; } = 20;

    /// <summary>
    /// Births allowed in any <see cref="GenesisWindowDays"/> days: the population grows at a steady pace
    /// and a lucky streak cannot flood the gangs (INV-03).
    /// </summary>
    public int MaxGenesisPerWindow { get; set; } = 6;

    /// <summary>Chance multiplier when the faction is one slot away from its cap (1.0 when empty).</summary>
    public double NearlyFullFactionMultiplier { get; set; } = 0.3;

    /// <summary>Genesis chance multiplier for an empty faction, falling to <see cref="NearlyFullFactionMultiplier"/>.</summary>
    public double EmptyFactionMultiplier { get; set; } = 1.5;

    public double InitialHate { get; set; } = 40.0;

    public int TraitsForSoldier { get; set; } = 2;

    public int TraitsForLieutenantOrAbove { get; set; } = 3;

    // Caps
    public int MaxActiveRivals { get; set; } = 24;

    public int MaxModPeds { get; set; } = 8;

    public int MaxMemoryEntries { get; set; } = 12;

    public int MaxScars { get; set; } = 4;

    // Daily tick
    public double HateDecayPerDay { get; set; } = 0.5;

    public double RetireHateThreshold { get; set; } = 10.0;

    public int RetireAfterDaysWithoutEncounter { get; set; } = 45;

    /// <summary>
    /// Forgotten rivals retire only from a faction holding at least this share of its places:
    /// retirement makes room, it does not empty a thin gang.
    /// </summary>
    public double RetireMinFactionShare { get; set; } = 0.5;

    public int MaxPromotionsPerFactionPerDay { get; set; } = 1;

    public int BossVacancyDays { get; set; } = 7;

    public double PowerStruggleChancePerFactionPerDay { get; set; } = 0.04;

    public double PowerStruggleLoserDiesChance { get; set; } = 0.3;

    public int PowerStruggleWinnerRenown { get; set; } = 50;

    public int MaxNarrativeEventsPerDay { get; set; } = 2;

    public int MaxCatchUpDays { get; set; } = 30;

    public double DesireThreshold { get; set; } = 30.0;

    public double ReadinessRampDays { get; set; } = 3.0;

    // Director (real minutes unless stated)
    public double DirectorIntervalSeconds { get; set; } = 30.0;

    public double WarmupMinutes { get; set; } = 15.0;

    public double GlobalCooldownMinutes { get; set; } = 20.0;

    public int MaxEncountersPerHour { get; set; } = 2;

    /// <summary>Gang ambushes are blocked from this wanted level up.</summary>
    public int GangBlockedFromWantedLevel { get; set; } = 3;

    public int PoliceRivalMinWantedLevel { get; set; } = 2;

    public float MinSpawnDistance { get; set; } = 80f;

    public float AmbushMaxDistance { get; set; } = 150f;

    public float HuntMinDistance { get; set; } = 200f;

    public float HuntMaxDistance { get; set; } = 400f;

    public float AbandonDistance { get; set; } = 500f;

    /// <summary>
    /// Health ratio under which a rival breaks off and runs, when none of his traits says otherwise
    /// (a hothead's 0 means he never runs). Rivals who live to come back are the point of the mod.
    /// </summary>
    public double DefaultFleeHealthRatio { get; set; } = 0.3;

    /// <summary>
    /// Chance that any rival "killed" by the player turns up again, once in his life, unless the body
    /// burned or blew up. Unkillable rivals use their trait's chance instead, whatever the cause.
    /// </summary>
    public double BaseCheatDeathChance { get; set; } = 0.5;

    /// <summary>The player and the rival are "in contact" within this distance.</summary>
    public float ContactDistance { get; set; } = 100f;

    /// <summary>The intro card shows when the rival gets this close (a braggart taunts from further away).</summary>
    public float IntroCardDistance { get; set; } = 60f;

    /// <summary>Selection weight multiplier per appearance in the last <see cref="RecentEncounterWindow"/> encounters.</summary>
    public double RecentEncounterPenalty { get; set; } = 0.5;

    public int RecentEncounterWindow { get; set; } = 5;

    /// <summary>
    /// A rival who already appears this many times among the last <see cref="Vendetta.Core.World.DirectorMemory.MaxRecent"/>
    /// encounters waits for others to have their turn (INV-12: no rival in more than 40 % of 20 encounters).
    /// </summary>
    public int MaxRecentAppearances { get; set; } = 7;

    public double AbandonNoContactMinutes { get; set; } = 5.0;

    public int SpawnRetryLimit { get; set; } = 3;

    public double SpawnRetryDelayMinutes { get; set; } = 5.0;

    public double RumorMinIntervalMinutes { get; set; } = 60.0;

    public double NotificationMinIntervalSeconds { get; set; } = 60.0;

    // Resolution
    public int RenownWhenRivalSurvives { get; set; } = 40;

    public double HateWhenRivalSurvives { get; set; } = 15.0;

    public int RenownWhenRivalKillsPlayer { get; set; } = 80;

    public double HateWhenRivalKillsPlayer { get; set; } = 10.0;

    public int RenownWhenPlayerFlees { get; set; } = 20;

    public double HateWhenPlayerFlees { get; set; } = 5.0;

    public int WoundedDaysMin { get; set; } = 1;

    public int WoundedDaysMax { get; set; } = 3;

    // Police rival
    public int RenownPerEscape { get; set; } = 30;

    public double HatePerEscape { get; set; } = 10.0;

    public int RenownPerArrest { get; set; } = 60;

    public int PartnerDelayDays { get; set; } = 7;

    public double PartnerInitialHate { get; set; } = 70.0;

    /// <summary>A police rival never retires while the player is wanted at least this often (game days).</summary>
    public int PoliceRetireAfterDaysWithoutPursuit { get; set; } = 7;

    public BalanceSettings Clone() => (BalanceSettings)MemberwiseClone();
}
