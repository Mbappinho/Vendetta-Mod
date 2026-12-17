using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Vendetta.Adapter.Gta6;
using Vendetta.Native;
using Xunit;

namespace Vendetta.Adapter.Gta6.Tests;

/// <summary>The C table of the plugin, played by C# functions, read through <see cref="NativeHost"/>.</summary>
public unsafe class NativeHostTests
{
    private static readonly List<string> Logged = new List<string>();
    private static VdCommand _lastCommand;

    [Fact]
    public void Struct_sizes_match_vendetta_abi_h()
    {
        Assert.Equal(Abi.SnapshotSize, sizeof(VdSnapshot));
        Assert.Equal(Abi.PedSize, sizeof(VdPed));
        Assert.Equal(Abi.CommandSize, sizeof(VdCommand));
        Assert.Equal(Abi.ResultSize, sizeof(VdResult));
        Assert.Equal(Abi.HostSize, sizeof(VdHost));
        Assert.Equal(104, (int)Marshal.OffsetOf<VdSnapshot>("Scripts"));
        Assert.Equal(80, (int)Marshal.OffsetOf<VdSnapshot>("Killer"));
        Assert.Equal(40, (int)Marshal.OffsetOf<VdPed>("Killer"));
        Assert.Equal(48, (int)Marshal.OffsetOf<VdCommand>("I1"));
        Assert.Equal(64, (int)Marshal.OffsetOf<VdHost>("Subtitle"));
    }

    [Fact]
    public void Snapshots_and_orders_cross_the_table()
    {
        VdHost table = Table();
        using var host = new NativeHost(&table);

        WorldSnapshot s = host.ReadSnapshot()!;
        Assert.Equal(7u, s.Sequence);
        Assert.Equal(2026, s.Year);
        Assert.Equal(3, s.WantedLevel);
        Assert.Equal(0x0040u, (uint)s.Flags);
        Assert.Equal(new uint[] { 0xEF4199F8 }, s.Scripts);
        Assert.Equal(new uint[] { 0xCB02BF1C, 0x1 }, s.Kits);
        PedSnapshot ped = Assert.Single(s.Peds);
        Assert.Equal(42, ped.Id);
        Assert.Equal(0.5f, ped.Health);
        Assert.Equal(WorldSnapshot.PlayerKiller, ped.Killer);
        Assert.True(ped.Has(PedFlags.InCombat));

        HostResult result = host.Send(new HostCommand { Kind = CommandKind.Spawn, Model = 0x43824AC80C07459EUL, Heading = 90f, A = 1f, B = 2f, I0 = 120, I1 = 55 }, 1000);
        Assert.True(result.Ok);
        Assert.Equal(1001, result.Ped);
        Assert.Equal((int)CommandKind.Spawn, _lastCommand.Kind);
        Assert.Equal(0x43824AC80C07459EUL, _lastCommand.Model);
        Assert.Equal(55, _lastCommand.I1);

        host.Log("é ok");
        Assert.Contains("é ok", Logged);

        host.Subtitle("Abel Duarte: Surprise. Je suis toujours là.", 4000);
        Assert.Contains("subtitle:Abel Duarte: Surprise. Je suis toujours là.", Logged);
        Assert.False(host.ShouldStop);
    }

    [Fact]
    public void A_bad_table_is_refused()
    {
        VdHost table = Table();
        table.AbiVersion = 99;
        Assert.Equal(Exports.ErrorBadHost, Exports.RunManaged(&table));
        Assert.Equal(Exports.ErrorBadHost, Exports.RunManaged(null));
    }

    private static VdHost Table() => new VdHost
    {
        Size = (uint)sizeof(VdHost),
        AbiVersion = Abi.Version,
        Log = &OnLog,
        Notify = &OnNotify,
        Snapshot = &OnSnapshot,
        Command = &OnCommand,
        ShouldStop = &OnShouldStop,
        Subtitle = &OnSubtitle,
    };

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnLog(byte* text) => Logged.Add(Marshal.PtrToStringUTF8((System.IntPtr)text)!);

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnNotify(byte* text, int ms) => Logged.Add("notify:" + Marshal.PtrToStringUTF8((System.IntPtr)text));

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnSubtitle(byte* text, int ms) => Logged.Add("subtitle:" + Marshal.PtrToStringUTF8((System.IntPtr)text));

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int OnSnapshot(VdSnapshot* s, VdPed* peds, int max)
    {
        s->Sequence = 7;
        s->Year = 2026;
        s->Wanted = 3;
        s->Flags = 0x0040;
        s->ScriptCount = 1;
        s->Scripts[0] = 0xEF4199F8;
        s->KitCount = 2;
        s->Kits[0] = 0xCB02BF1C;
        s->Kits[1] = 0x1;
        peds[0] = new VdPed { Id = 42, Health = 0.5f, Killer = -1, Flags = 0x05 };
        return 1;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int OnCommand(VdCommand* command, VdResult* result, int timeout)
    {
        _lastCommand = *command;
        result->Ped = 1001;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int OnShouldStop() => 0;
}
