using System;
using System.Runtime.InteropServices;
using System.Text;
using Vendetta.Adapter.Gta6;
using Vendetta.Core.Bridge;

namespace Vendetta.Native;

/// <summary>IGta6Host over the plugin's function table (vd_host). Only used from the adapter's thread.</summary>
public sealed unsafe class NativeHost : IGta6Host, IDisposable
{
    private readonly VdHost* _host;
    private VdSnapshot* _snapshot;
    private VdPed* _peds;

    public NativeHost(VdHost* host)
    {
        if (host == null)
        {
            throw new ArgumentNullException(nameof(host));
        }

        _host = host;
        _snapshot = (VdSnapshot*)NativeMemory.AllocZeroed((nuint)sizeof(VdSnapshot));
        _peds = (VdPed*)NativeMemory.AllocZeroed((nuint)(sizeof(VdPed) * Abi.MaxPeds));
    }

    public bool ShouldStop => _host->ShouldStop != null && _host->ShouldStop() != 0;

    public static string? Utf8(byte* text) => text == null ? null : Marshal.PtrToStringUTF8((IntPtr)text);

    public WorldSnapshot? ReadSnapshot()
    {
        if (_host->Snapshot == null)
        {
            return null;
        }

        _snapshot->Size = (uint)sizeof(VdSnapshot);
        int count = _host->Snapshot(_snapshot, _peds, Abi.MaxPeds);
        if (count < 0)
        {
            return null;
        }

        VdSnapshot* s = _snapshot;
        var snapshot = new WorldSnapshot
        {
            Sequence = s->Sequence,
            RealMilliseconds = s->RealMs,
            Year = s->Year,
            Month = s->Month,
            DayOfMonth = s->Day,
            Hour = s->Hour,
            Minute = s->Minute,
            WantedLevel = s->Wanted,
            Player = new Vec3(s->X, s->Y, s->Z),
            Heading = s->Heading,
            Health = s->Health,
            Flags = (PlayerFlags)s->Flags,
            PlayerModel = s->PlayerModel,
            PlayerWeapon = s->PlayerWeapon,
            DeathCause = s->DeathCause,
            Killer = s->Killer,
            Keys = (HostKeys)s->Keys,
        };

        int peds = Math.Min(count, Abi.MaxPeds);
        for (int i = 0; i < peds; i++)
        {
            VdPed* p = _peds + i;
            snapshot.Peds.Add(new PedSnapshot
            {
                Id = p->Id,
                Position = new Vec3(p->X, p->Y, p->Z),
                Health = p->Health,
                Model = p->Model,
                ModelKey = p->ModelKey,
                Group = p->Group,
                DeathCause = p->DeathCause,
                Killer = p->Killer,
                Flags = (PedFlags)p->Flags,
            });
        }

        snapshot.Scripts = Copy(s->Scripts, s->ScriptCount, Abi.MaxScripts);
        snapshot.Kits = Copy(s->Kits, s->KitCount, Abi.MaxKits);
        return snapshot;
    }

    public HostResult Send(HostCommand command, int timeoutMilliseconds)
    {
        if (command == null)
        {
            throw new ArgumentNullException(nameof(command));
        }

        if (_host->Command == null)
        {
            return HostResult.Of(HostStatus.Unsupported);
        }

        var c = new VdCommand
        {
            Kind = (int)command.Kind,
            I0 = command.I0,
            Ped = command.Ped,
            Model = command.Model,
            X = command.Position.X,
            Y = command.Position.Y,
            Z = command.Position.Z,
            Heading = command.Heading,
            A = command.A,
            B = command.B,
            I1 = command.I1,
        };
        var r = default(VdResult);
        int status = _host->Command(&c, &r, timeoutMilliseconds);
        return new HostResult { Status = status, Ped = r.Ped, Position = new Vec3(r.X, r.Y, r.Z) };
    }

    public void Log(string message)
    {
        if (_host->Log != null)
        {
            WithUtf8(message, text => _host->Log(text));
        }
    }

    public void Notify(string message, int durationMilliseconds)
    {
        if (_host->Notify != null)
        {
            WithUtf8(message, text => _host->Notify(text, durationMilliseconds));
        }
    }

    public void Subtitle(string line, int durationMilliseconds)
    {
        if (_host->Subtitle != null)
        {
            WithUtf8(line, text => _host->Subtitle(text, durationMilliseconds));
        }
        else
        {
            Notify(line, durationMilliseconds);
        }
    }

    public void Dispose()
    {
        NativeMemory.Free(_snapshot);
        NativeMemory.Free(_peds);
        _snapshot = null;
        _peds = null;
    }

    private static uint[] Copy(uint* source, int count, int max)
    {
        int n = Math.Max(0, Math.Min(count, max));
        var values = new uint[n];
        for (int i = 0; i < n; i++)
        {
            values[i] = source[i];
        }

        return values;
    }

    private delegate void Utf8Action(byte* text);

    private static void WithUtf8(string message, Utf8Action action)
    {
        byte[] bytes = Encoding.UTF8.GetBytes((message ?? string.Empty) + "\0");
        fixed (byte* text = bytes)
        {
            action(text);
        }
    }
}
