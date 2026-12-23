using System.Linq;
using Vendetta.Adapter.Gta6;
using Vendetta.Core.Bridge;
using Vendetta.Core.Model;
using Xunit;

namespace Vendetta.Adapter.Gta6.Tests;

/// <summary>A rival keeps the very ped he was born from (his face) between his returns.</summary>
public class KeptPedTests
{
    private static readonly Appearance Born = new Appearance { ModelKey = "ie_gange_m_00", Seed = 3 };

    private static SquadRequest Return(int rivalId) => new SquadRequest
    {
        RivalId = rivalId,
        FactionId = "saltwater_kings",
        EscortCount = 1,
        Position = new Vec3(60, 0, 0),
        Heading = 90f,
        RivalAppearance = Born,
    };

    /// <summary>A wounded passer-by, on screen 10 m away, just after a rival was born from him.</summary>
    private static Rig Born_from(long ped, out PedSnapshot source)
    {
        var rig = new Rig();
        source = rig.Host.AddPed(ped, new Vec3(10, 0, 0), flags: PedFlags.Alive | PedFlags.OnScreen | PedFlags.Damaged);
        source.Health = 0.1f;
        rig.Step();
        return rig;
    }

    [Fact]
    public void His_own_ped_is_hidden_once_off_screen_and_far_then_brought_back()
    {
        Rig rig = Born_from(7, out PedSnapshot source);
        Assert.True(rig.Bridge.Keep(1, new PedHandle(7), "SARC0001"));
        Assert.Equal(7, rig.Host.Of(CommandKind.Keep).Single().Ped);
        Assert.Equal(7, rig.Bridge.KeptPedOf(1));

        // In view, then off screen but close: not hidden.
        rig.Step();
        source.Flags &= ~PedFlags.OnScreen;
        rig.Step();
        Assert.Empty(rig.Host.Of(CommandKind.Hide));

        source.Position = new Vec3(120, 0, 0);
        rig.Step();
        HostCommand hide = rig.Host.Of(CommandKind.Hide).Single();
        Assert.Equal(120f, hide.Position.X);
        Assert.Equal(-Gta6Bridge.HideDepth, hide.Position.Z);
        Assert.True(rig.Bridge.IsKeptHidden(1));

        SpawnedSquad? squad = rig.Bridge.SpawnSquad(Return(1));
        Assert.NotNull(squad);
        Assert.Equal(7, squad!.Rival.Value);
        Assert.True(rig.Bridge.LastRivalWasKept);
        HostCommand bring = rig.Host.Of(CommandKind.Bring).Single();
        Assert.Equal(new Vec3(60, 0, 0), bring.Position);
        Assert.Equal(90f, bring.Heading);
        // Only the escort is a new ped.
        Assert.Single(rig.Host.Of(CommandKind.Spawn));
        Assert.Equal("ie_gange_m_00", rig.Bridge.LastRivalModel);
        Assert.Equal("ie_gange_m_00", rig.Bridge.Inspect(squad.Rival)!.ModelKey);
        Assert.False(rig.Bridge.IsKeptHidden(1));
    }

    [Fact]
    public void A_rival_who_survives_goes_back_into_hiding_instead_of_being_deleted()
    {
        Rig rig = Born_from(7, out _);
        rig.Bridge.Keep(1, new PedHandle(7), "SARC0001");
        SpawnedSquad squad = rig.Bridge.SpawnSquad(Return(1))!;
        rig.Step();

        rig.Bridge.Despawn(squad.Rival, onlyWhenOffscreen: true);
        Assert.Contains(rig.Host.Of(CommandKind.Release), c => c.Ped == 7);
        PedSnapshot ped = rig.Host.Peds[7];
        ped.Flags &= ~PedFlags.OnScreen;
        ped.Position = new Vec3(200, 0, 0);
        rig.Step();

        Assert.Contains(rig.Host.Of(CommandKind.Hide), c => c.Ped == 7);
        Assert.DoesNotContain(rig.Host.Of(CommandKind.Delete), c => c.Ped == 7);
        Assert.True(rig.Bridge.IsKeptHidden(1));

        // His next return is the same ped again.
        Assert.Equal(7, rig.Bridge.SpawnSquad(Return(1))!.Rival.Value);
        Assert.Equal(2, rig.Host.Of(CommandKind.Bring).Count());
    }

    [Fact]
    public void A_rival_killed_as_his_own_ped_is_deleted_and_forgotten()
    {
        Rig rig = Born_from(7, out _);
        rig.Bridge.Keep(1, new PedHandle(7), "SARC0001");
        SpawnedSquad squad = rig.Bridge.SpawnSquad(Return(1))!;
        rig.Step();
        rig.Host.Peds[7].Flags = PedFlags.Mod;
        rig.Step();
        rig.Bridge.Despawn(squad.Rival, onlyWhenOffscreen: false);

        Assert.Contains(rig.Host.Of(CommandKind.Delete), c => c.Ped == 7);
        Assert.Equal(0, rig.Bridge.KeptCount);
    }

    [Fact]
    public void A_ped_the_game_no_longer_has_falls_back_to_the_birth_model_without_a_word()
    {
        Rig rig = Born_from(7, out _);
        rig.Bridge.Keep(1, new PedHandle(7), "SARC0001");
        rig.Host.Peds.Remove(7);
        for (int i = 0; i < 30; i++)
        {
            rig.Step();
        }

        Assert.Equal(0, rig.Bridge.KeptCount);
        SpawnedSquad squad = rig.Bridge.SpawnSquad(Return(1))!;
        Assert.False(rig.Bridge.LastRivalWasKept);
        Assert.Equal(ModelKey.Of("ie_gange_m_00"), rig.Host.Of(CommandKind.Spawn).First().Model);
        Assert.NotEqual(7, squad.Rival.Value);
        Assert.Empty(rig.Host.Notifications);
    }

    [Fact]
    public void After_a_restart_nothing_is_kept_and_he_comes_back_with_his_model()
    {
        // A new bridge (the game was restarted): the plugin's ids are new, nothing is kept.
        var rig = new Rig();
        rig.Step();
        SpawnedSquad squad = rig.Bridge.SpawnSquad(Return(1))!;
        Assert.False(rig.Bridge.LastRivalWasKept);
        Assert.Empty(rig.Host.Of(CommandKind.Bring));
        Assert.Equal(ModelKey.Of("ie_gange_m_00"), rig.Host.Of(CommandKind.Spawn).First().Model);
        Assert.NotNull(squad);
        Assert.Empty(rig.Host.Notifications);
    }

    [Fact]
    public void A_brought_ped_that_is_gone_falls_back_to_the_birth_model()
    {
        Rig rig = Born_from(7, out _);
        rig.Bridge.Keep(1, new PedHandle(7), "SARC0001");
        rig.Host.Peds.Remove(7);

        SpawnedSquad squad = rig.Bridge.SpawnSquad(Return(1))!;
        Assert.Single(rig.Host.Of(CommandKind.Bring));
        Assert.False(rig.Bridge.LastRivalWasKept);
        Assert.Equal(2, rig.Host.Of(CommandKind.Spawn).Count());
        Assert.NotEqual(7, squad.Rival.Value);
        Assert.Equal(0, rig.Bridge.KeptCount);
    }

    [Fact]
    public void Past_five_the_one_kept_longest_is_let_go()
    {
        var rig = new Rig();
        for (long id = 1; id <= 6; id++)
        {
            rig.Host.AddPed(id, new Vec3(10 * id, 0, 0), flags: PedFlags.Alive | PedFlags.OnScreen);
        }

        rig.Step();
        for (int rival = 1; rival <= 6; rival++)
        {
            Assert.True(rig.Bridge.Keep(rival, new PedHandle(rival), "SARC0001"));
        }

        Assert.Equal(5, rig.Bridge.KeptCount);
        Assert.Equal(0, rig.Bridge.KeptPedOf(1));
        Assert.Equal(6, rig.Bridge.KeptPedOf(6));
        Assert.Contains(rig.Host.Of(CommandKind.Delete), c => c.Ped == 1);
        // Let go in view: hidden first, so that it does not stay on screen.
        Assert.Contains(rig.Host.Of(CommandKind.Hide), c => c.Ped == 1);
    }

    [Fact]
    public void Kept_peds_of_dead_rivals_or_of_another_slot_are_let_go()
    {
        var rig = new Rig();
        rig.Host.AddPed(1, new Vec3(10, 0, 0));
        rig.Host.AddPed(2, new Vec3(20, 0, 0));
        rig.Host.AddPed(3, new Vec3(30, 0, 0));
        rig.Step();
        rig.Bridge.Keep(1, new PedHandle(1), "SARC0001");
        rig.Bridge.Keep(2, new PedHandle(2), "SARC0001");
        rig.Bridge.Keep(3, new PedHandle(3), "SARC0002");

        rig.Bridge.PruneKept("SARC0001", id => id != 2);
        Assert.Equal(1, rig.Bridge.KeptPedOf(1));
        Assert.Equal(0, rig.Bridge.KeptPedOf(2));
        Assert.Equal(0, rig.Bridge.KeptPedOf(3));
        Assert.Contains(rig.Host.Of(CommandKind.Delete), c => c.Ped == 2);
        Assert.Contains(rig.Host.Of(CommandKind.Delete), c => c.Ped == 3);
    }

    [Fact]
    public void Nothing_is_kept_when_turned_off_or_refused_by_the_plugin()
    {
        var off = new Rig(TestData.Config("{ \"keepRivalPeds\": false }"));
        off.Host.AddPed(7, new Vec3(10, 0, 0));
        off.Step();
        Assert.False(off.Bridge.Keep(1, new PedHandle(7), "SARC0001"));
        Assert.Empty(off.Host.Of(CommandKind.Keep));

        Rig refused = Born_from(7, out _);
        refused.Host.KeepStatus = HostStatus.Unsupported;
        Assert.False(refused.Bridge.Keep(1, new PedHandle(7), "SARC0001"));
        Assert.Equal(0, refused.Bridge.KeptCount);
        Assert.Contains(refused.Host.Logs, l => l.Contains("cannot be kept (unsupported)"));

        Rig dead = Born_from(7, out PedSnapshot source);
        source.Flags = PedFlags.None;
        dead.Step();
        Assert.False(dead.Bridge.Keep(1, new PedHandle(7), "SARC0001"));
    }

    [Fact]
    public void One_ped_cannot_be_kept_by_two_rivals()
    {
        Rig rig = Born_from(7, out _);
        Assert.True(rig.Bridge.Keep(1, new PedHandle(7), "SARC0001"));
        Assert.False(rig.Bridge.Keep(2, new PedHandle(7), "SARC0001"));
        Assert.Equal(7, rig.Bridge.KeptPedOf(1));
        Assert.Equal(0, rig.Bridge.KeptPedOf(2));
        Assert.True(rig.Bridge.IsKeptPed(new PedHandle(7)));
    }

    [Fact]
    public void Failed_hide_or_bring_deletes_the_ped_instead_of_leaking_it()
    {
        Rig hideFail = Born_from(7, out PedSnapshot source);
        Assert.True(hideFail.Bridge.Keep(1, new PedHandle(7), "SARC0001"));
        hideFail.Host.Kept.Remove(7);
        source.Flags &= ~PedFlags.OnScreen;
        source.Position = new Vec3(120, 0, 0);
        hideFail.Step();
        Assert.Equal(0, hideFail.Bridge.KeptCount);
        Assert.Contains(hideFail.Host.Of(CommandKind.Delete), c => c.Ped == 7);

        Rig bringFail = Born_from(8, out PedSnapshot source8);
        Assert.True(bringFail.Bridge.Keep(2, new PedHandle(8), "SARC0001"));
        source8.Flags = PedFlags.None;
        Assert.False(bringFail.Bridge.SpawnSquad(Return(2)) == null);
        Assert.False(bringFail.Bridge.LastRivalWasKept);
        Assert.Equal(0, bringFail.Bridge.KeptCount);
        Assert.Contains(bringFail.Host.Of(CommandKind.Delete), c => c.Ped == 8);
    }

    [Fact]
    public void A_brought_ped_does_not_flee_on_the_stale_pre_bring_snapshot_or_delayed_refresh()
    {
        Rig rig = Born_from(7, out PedSnapshot source);
        source.Health = 0.03f;
        rig.Step();
        Assert.True(rig.Bridge.Keep(1, new PedHandle(7), "SARC0001"));
        source.Flags &= ~PedFlags.OnScreen;
        source.Position = new Vec3(120, 0, 0);
        rig.Step();
        Assert.True(rig.Bridge.IsKeptHidden(1));

        SquadRequest request = Return(1);
        request.FleeHealthRatio = 0.25;
        SpawnedSquad squad = rig.Bridge.SpawnSquad(request)!;

        // Same snapshot as before Bring: Inspect and Tend must ignore stale health/position.
        PedInfo info = rig.Bridge.Inspect(squad.Rival)!;
        Assert.Equal(1f, info.HealthRatio);
        Assert.Equal(new Vec3(60, 0, 0), info.Position);
        rig.Bridge.Tend();
        Assert.Empty(rig.Host.Of(CommandKind.Flee));

        // Delayed watch-fiber snapshot still reporting 3% health within BringGraceMilliseconds.
        rig.Host.Peds[7].Health = 0.03f;
        rig.Step(250);
        Assert.Empty(rig.Host.Of(CommandKind.Flee));

        // Fresh snapshot arrives with restored health, then the rival is genuinely wounded.
        rig.Host.Peds[7].Health = 1f;
        rig.Step(250);
        Assert.Empty(rig.Host.Of(CommandKind.Flee));

        rig.Host.Peds[7].Health = 0.15f;
        rig.Step(250);
        Assert.Single(rig.Host.Of(CommandKind.Flee), c => c.Ped == 7);
    }

    [Fact]
    public void A_brought_ped_eventually_allows_flee_after_bring_grace_if_health_stays_low()
    {
        Rig rig = Born_from(7, out PedSnapshot source);
        source.Health = 0.03f;
        rig.Step();
        Assert.True(rig.Bridge.Keep(1, new PedHandle(7), "SARC0001"));
        source.Flags &= ~PedFlags.OnScreen;
        source.Position = new Vec3(120, 0, 0);
        rig.Step();

        SquadRequest request = Return(1);
        request.FleeHealthRatio = 0.25;
        rig.Bridge.SpawnSquad(request);
        rig.Host.Peds[7].Health = 0.03f;

        for (int i = 0; i < 5; i++)
        {
            rig.Step(250);
        }

        Assert.Empty(rig.Host.Of(CommandKind.Flee));

        // Reaching BringGraceMilliseconds (1500 ms): flee is no longer blocked forever.
        rig.Step(250);
        Assert.Single(rig.Host.Of(CommandKind.Flee), c => c.Ped == 7);
    }
}
