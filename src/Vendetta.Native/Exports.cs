using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Vendetta.Adapter.Gta6;

namespace Vendetta.Native;

/// <summary>
/// The library's C entry points. The plugin calls vd_run from a thread of its own (never a ScriptHook VI
/// fiber: .NET does not follow fiber switches), and it returns when the plugin asks to stop.
/// </summary>
public static unsafe class Exports
{
    public const int ErrorBadHost = -2;
    public const int ErrorCrashed = -3;

    [UnmanagedCallersOnly(EntryPoint = "vd_abi_version", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static uint AbiVersion() => Abi.Version;

    /// <summary>Runs the adapter until host->should_stop() says 1. 0 on a normal stop, negative on an error.</summary>
    [UnmanagedCallersOnly(EntryPoint = "vd_run", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int Run(VdHost* host) => RunManaged(host);

    /// <summary>
    /// Plays <see cref="SelfTest"/> (a whole playthrough on a scripted game, save and load included) in the
    /// native library itself. Returns the number of failures, or a negative code if it crashed.
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "vd_selftest", CallConvs = new[] { typeof(CallConvCdecl) })]
    public static int SelfTestEntry(byte* dataDir, byte* saveDir, delegate* unmanaged[Cdecl]<byte*, void> log)
    {
        void Write(string line)
        {
            if (log != null)
            {
                byte[] bytes = System.Text.Encoding.UTF8.GetBytes(line + "\0");
                fixed (byte* text = bytes)
                {
                    log(text);
                }
            }
        }

        JsonTypes.Keep();
        try
        {
            return SelfTest.Run(NativeHost.Utf8(dataDir) ?? string.Empty, NativeHost.Utf8(saveDir) ?? string.Empty, Write).Count;
        }
        catch (Exception ex)
        {
            try
            {
                Write("exception: " + ex);
            }
            catch (Exception)
            {
                // Never let a managed exception escape an UnmanagedCallersOnly entry point.
            }

            return ErrorCrashed;
        }
    }

    public static int RunManaged(VdHost* host)
    {
        if (host == null || host->Size < (uint)sizeof(VdHost) || host->AbiVersion != Abi.Version || !AbiSizes.Match())
        {
            return ErrorBadHost;
        }

        JsonTypes.Keep();
        NativeHost? native = null;
        try
        {
            native = new NativeHost(host);
            string data = NativeHost.Utf8(host->DataDir) ?? string.Empty;
            string saves = NativeHost.Utf8(host->SaveDir) ?? string.Empty;
            native.Log("Vendetta " + Vendetta.Core.Engine.VendettaHost.ModVersion + " (native .NET): data " + data + ", saves " + saves);
            return Gta6Runtime.Run(native, data, saves);
        }
        catch (Exception ex)
        {
            try
            {
                native?.Log("stopped on error: " + ex);
            }
            catch (Exception)
            {
                // Nothing left to report to.
            }

            return ErrorCrashed;
        }
        finally
        {
            native?.Dispose();
        }
    }
}
