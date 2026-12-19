using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace Vendetta.Adapter.Vise;

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ViseStrView
{
    public byte* Data;
    public nuint Len;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ViseNativeCtx
{
    public const int MaxArgs = 32;
    public const int MaxReturns = 4;

    public uint Size;
    public uint ArgCount;
    public uint ReturnCount;
    public uint Flags;
    public fixed ulong Args[MaxArgs];
    public fixed ulong Returns[MaxReturns];
}

/// <summary>Prefix of VISE's host vtable (ABI 1.7). Only the fields used by the adapter are declared.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ViseHostApi
{
    public uint Size;
    public ushort AbiMajor;
    public ushort AbiMinor;
    public void* Ctx;
    public nint Log;
    public nint RegisterTick;
    public nint UnregisterTick;
    public nint QueryCapability;
    public nint RegisterUi;
    public nint UnregisterUi;
    public nint InvokeNative;
    public nint InvokeInterface;
    public nint ResolveNativeName;
}

/// <summary>The loader's own callbacks, passed to managed Start. Minimum size 16.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct ViseLoaderApi
{
    public uint Size;
    public nint InvokeNative;
}

/// <summary>Thin wrappers over the VISE host C ABI.</summary>
internal sealed unsafe class ViseNative
{
    private const uint LoaderApiMinSize = 16;
    private readonly ViseHostApi* _host;
    private readonly nint _loaderInvokeNative;
    private readonly Dictionary<string, ulong> _cache = new Dictionary<string, ulong>(StringComparer.Ordinal);

    public ViseNative(IntPtr hostPointer, IntPtr loaderApiPointer)
    {
        _host = (ViseHostApi*)hostPointer;
        if (_host == null || _host->Size < 88 || _host->AbiMajor != 1 || _host->Log == 0 || _host->InvokeNative == 0)
        {
            throw new InvalidOperationException("Unsupported VISE host ABI.");
        }

        if (loaderApiPointer != IntPtr.Zero)
        {
            var loader = (ViseLoaderApi*)loaderApiPointer;
            if (loader->Size >= LoaderApiMinSize && loader->InvokeNative != 0)
            {
                _loaderInvokeNative = loader->InvokeNative;
            }
        }
    }

    public int AbiMinor => _host->AbiMinor;

    public void Log(int level, string message)
    {
        if (_host == null || _host->Log == 0)
        {
            return;
        }

        byte[] bytes = Encoding.UTF8.GetBytes(message ?? string.Empty);
        var view = new ViseStrView();
        fixed (byte* p = bytes)
        {
            view.Data = p;
            view.Len = (nuint)bytes.Length;
            ((delegate* unmanaged[Cdecl]<void*, int, ViseStrView, void>)_host->Log)(_host->Ctx, level, view);
        }
    }

    /// <summary>Resolves a native by name only; 0 when the host does not know it (no guessed hash fallback).</summary>
    public ulong Resolve(string name)
    {
        if (_cache.TryGetValue(name, out ulong cached))
        {
            return cached;
        }

        ulong hash = 0;
        if (_host != null && _host->ResolveNativeName != 0)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(name);
            fixed (byte* p = bytes)
            {
                var view = new ViseStrView { Data = p, Len = (nuint)bytes.Length };
                int status = ((delegate* unmanaged[Cdecl]<void*, ViseStrView, ulong*, int>)_host->ResolveNativeName)(
                    _host->Ctx, view, &hash);
                if (status != 0)
                {
                    hash = 0;
                }
            }
        }

        _cache[name] = hash;
        if (hash == 0)
        {
            Log(3, "Vendetta: could not resolve native " + name);
        }

        return hash;
    }

    public bool Invoke(ulong hash, ViseNativeCtx* ctx)
    {
        if (hash == 0 || _host == null)
        {
            return false;
        }

        // With the loader's API the call is queued to the VISE tick callback running on
        // the game's script thread; direct host calls remain the fallback for tests/old loaders.
        if (_loaderInvokeNative != 0)
        {
            return ((delegate* unmanaged[Cdecl]<ulong, ViseNativeCtx*, int>)_loaderInvokeNative)(hash, ctx) == 0;
        }

        if (_host->InvokeNative == 0)
        {
            return false;
        }

        return ((delegate* unmanaged[Cdecl]<void*, ulong, ViseNativeCtx*, int>)_host->InvokeNative)(
            _host->Ctx, hash, ctx) == 0;
    }
}
