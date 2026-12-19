using System;
using Vendetta.Adapter.Vise;
using Vendetta.Core.Bridge;
using Xunit;

namespace Vendetta.Adapter.Vise.Tests;

public sealed class ViseAdapterTests
{
    [Fact]
    public void ModelHash_IsCaseInsensitiveAndNormalisesSlashes()
    {
        ulong lower = ViseGameBridge.ModelHash64("ie_gange_m_00");
        ulong upper = ViseGameBridge.ModelHash64("IE_GANGE_M_00");
        ulong slash = ViseGameBridge.ModelHash64("PEDS\\IE_GANGE_M_00");
        ulong lowerSlash = ViseGameBridge.ModelHash64("peds/ie_gange_m_00");

        Assert.NotEqual(0UL, lower);
        Assert.Equal(lower, upper);
        Assert.Equal(lowerSlash, slash);
    }

    [Fact]
    public void ModelHash_MatchesKnownViseModelKey()
    {
        // Regression vector: VISE resolves this GTA VI 1.0.2.1 model name to the same low 64 bits.
        Assert.Equal(0x4BEC7AD8E68C98D3UL, ViseGameBridge.ModelHash64("a_m_y_skater_01"));
    }

    [Fact]
    public void OffsetSpawn_LeavesFirstPedAtCentreAndSpreadsEscorts()
    {
        var centre = new Vec3(10f, 20f, 3f);
        Vec3 first = ViseGameBridge.OffsetSpawn(centre, 0f, 0);
        Assert.Equal(centre.X, first.X, 3);
        Assert.Equal(centre.Y, first.Y, 3);
        Assert.Equal(centre.Z, first.Z, 3);

        Vec3 right = ViseGameBridge.OffsetSpawn(centre, 0f, 1);
        Assert.Equal(10f, right.X, 3);
        Assert.Equal(21.6f, right.Y, 3);
        Assert.Equal(3f, right.Z, 3);

        Vec3 left = ViseGameBridge.OffsetSpawn(centre, 0f, 2);
        Assert.Equal(10f, left.X, 3);
        Assert.Equal(18.4f, left.Y, 3);
    }

    [Fact]
    public void FindSpawnPoint_UsesRequestedDistanceAndGoldenAngle()
    {
        var near = new Vec3(100f, 200f, 50f);
        Vec3? point = ViseGameBridge.ComputeSpawnPoint(near, 6f, 12f, 0.0, (x, y, z) => z);
        Assert.NotNull(point);
        Assert.Equal(106f, point!.Value.X, 2);
        Assert.Equal(200f, point.Value.Y, 2);
        Assert.Equal(50f, point.Value.Z, 2);
    }

    [Fact]
    public void FindSpawnPoint_ClampsSeabedProbeToPlayerHeight()
    {
        var near = new Vec3(0f, 0f, 20f);
        Vec3? point = ViseGameBridge.ComputeSpawnPoint(near, 10f, 10f, 0.0, (x, y, z) => -5f);
        Assert.NotNull(point);
        Assert.Equal(20f, point!.Value.Z, 3);

        Vec3? low = ViseGameBridge.ComputeSpawnPoint(near, 10f, 10f, 0.0, (x, y, z) => 18f);
        Assert.NotNull(low);
        Assert.Equal(18f, low!.Value.Z, 3);
    }

    [Fact]
    public void FindSpawnPoint_RejectsNonFiniteResultAndInvalidDistrict()
    {
        Vec3? bad = ViseGameBridge.ComputeSpawnPoint(new Vec3(float.NaN, 0f, 0f), 5f, 5f, 1.0, null);
        Assert.Null(bad);

        var near = new Vec3(0f, 0f, 10f);
        Vec3? nanProbe = ViseGameBridge.ComputeSpawnPoint(near, 5f, 5f, 1.0, (x, y, z) => float.NaN);
        Assert.NotNull(nanProbe);
        Assert.Equal(10f, nanProbe!.Value.Z, 3);
    }

    [Theory]
    [InlineData(5, 0.0, 35)]
    [InlineData(5, 1.0, 65)]
    [InlineData(1, 0.0, 27)]
    [InlineData(20, 1.0, 90)]
    [InlineData(-3, -2.0, 27)]
    public void Accuracy_UsesPowerAndBonusWithinLimits(int power, double bonus, int expected)
    {
        Assert.Equal(expected, ViseGameBridge.ComputeAccuracy(power, bonus));
    }

    [Fact]
    public void ClockDate_Uses1900EpochAndGtaZeroBasedMonths()
    {
        Assert.Equal(0L, ViseGameBridge.DateMinutesFrom1900(1900, 0, 1));
        Assert.Equal(1440L, ViseGameBridge.DateMinutesFrom1900(1900, 0, 2));
        Assert.Equal(
            ViseGameBridge.DateMinutesFrom1900(1900, 11, 1),
            ViseGameBridge.DateMinutesFrom1900(1900, 12, 1));
        Assert.Equal(46021L * 1440L, ViseGameBridge.DateMinutesFrom1900(2026, 0, 1));
        Assert.Null(ViseGameBridge.DateMinutesFrom1900(1899, 0, 1));
        Assert.Null(ViseGameBridge.DateMinutesFrom1900(0, 0, 1));
    }

    [Theory]
    [InlineData("EF4199F8", 0xEF4199F8u)]
    [InlineData("ef4199f8", 0xEF4199F8u)]
    [InlineData(" 0xEF4199F8 ", 0xEF4199F8u)]
    [InlineData("1", 1u)]
    public void ParseScriptHash_ReadsHexHashes(string text, uint expected)
    {
        Assert.Equal(expected, ViseGameBridge.ParseScriptHash(text));
    }

    [Theory]
    [InlineData("")]
    [InlineData("0x")]
    [InlineData("EF4199F80")]
    [InlineData("not-hex")]
    [InlineData("EF 4199F8")]
    public void ParseScriptHash_RejectsMalformedHashes(string text)
    {
        Assert.Equal(0u, ViseGameBridge.ParseScriptHash(text));
    }

    [Fact]
    public void ParseScriptHash_RejectsNull()
    {
        Assert.Equal(0u, ViseGameBridge.ParseScriptHash(null));
    }

    [Fact]
    public void DeferredDespawn_WaitsForDeadOrFarOffscreenPed()
    {
        Assert.True(ViseGameBridge.CanDeleteDeferred(false, true, 1f, 80f));
        Assert.True(ViseGameBridge.CanDeleteDeferred(false, false, 1f, 80f));
        Assert.False(ViseGameBridge.CanDeleteDeferred(true, true, 200f, 80f));
        Assert.False(ViseGameBridge.CanDeleteDeferred(true, false, 79.9f, 80f));
        Assert.True(ViseGameBridge.CanDeleteDeferred(true, false, 80f, 80f));
        Assert.True(ViseGameBridge.CanDeleteDeferred(true, false, 120f, 80f));
    }
    [Theory]
    [InlineData(false, true, false, true)]
    [InlineData(false, false, true, true)]
    [InlineData(false, false, false, false)]
    [InlineData(true, true, true, false)]
    public void IsLoadJump_IgnoresFastRespawnAndNeedsMovementOrClockBack(bool respawn, bool moved, bool clockBack, bool expected)
    {
        Assert.Equal(expected, ViseGameBridge.IsLoadJump(respawn, moved, clockBack));
    }

    [Fact]
    public void LoaderApi_MatchesNativeStructSize()
    {
        Assert.Equal(16, System.Runtime.InteropServices.Marshal.SizeOf<ViseLoaderApi>());
    }

}
