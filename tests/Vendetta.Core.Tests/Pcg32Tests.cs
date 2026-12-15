using System;
using System.Collections.Generic;
using System.Linq;
using Vendetta.Core.Randomness;
using Xunit;

namespace Vendetta.Core.Tests;

public class Pcg32Tests
{
    [Fact]
    public void Matches_the_reference_implementation()
    {
        // Values printed by pcg32-demo from the PCG reference code, seeded with (42, 54).
        var rng = new Pcg32(42UL, 54UL);
        uint[] expected = { 0xa15c02b7u, 0x7b47f409u, 0xba1d3330u, 0x83d2f293u, 0xbfa4784bu, 0xcbed606eu };

        uint[] actual = expected.Select(_ => rng.NextUInt()).ToArray();

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Same_seed_and_stream_give_the_same_sequence()
    {
        var a = new Pcg32(1234UL, 7UL);
        var b = new Pcg32(1234UL, 7UL);

        for (int i = 0; i < 1000; i++)
        {
            Assert.Equal(a.NextUInt(), b.NextUInt());
        }
    }

    [Fact]
    public void Different_streams_give_different_sequences()
    {
        var a = new Pcg32(1234UL, 1UL);
        var b = new Pcg32(1234UL, 2UL);

        int equal = Enumerable.Range(0, 100).Count(_ => a.NextUInt() == b.NextUInt());

        Assert.True(equal < 5);
    }

    [Fact]
    public void Restored_generator_continues_the_sequence()
    {
        var original = new Pcg32(99UL, 3UL);
        for (int i = 0; i < 17; i++)
        {
            original.NextUInt();
        }

        Pcg32 restored = Pcg32.FromState(original.State, original.Increment);

        for (int i = 0; i < 100; i++)
        {
            Assert.Equal(original.NextUInt(), restored.NextUInt());
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(7)]
    [InlineData(1000)]
    public void NextInt_stays_within_bounds(int max)
    {
        var rng = new Pcg32(5UL, 5UL);
        for (int i = 0; i < 2000; i++)
        {
            int value = rng.NextInt(max);
            Assert.InRange(value, 0, max - 1);
        }
    }

    [Fact]
    public void NextInt_is_roughly_uniform()
    {
        var rng = new Pcg32(2026UL, 12UL);
        var counts = new int[6];
        const int draws = 60000;
        for (int i = 0; i < draws; i++)
        {
            counts[rng.NextInt(6)]++;
        }

        foreach (int count in counts)
        {
            Assert.InRange(count, 9400, 10600);
        }
    }

    [Fact]
    public void NextInt_rejects_invalid_bounds()
    {
        var rng = new Pcg32(1UL, 1UL);
        Assert.Throws<ArgumentOutOfRangeException>(() => rng.NextInt(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => rng.NextInt(5, 5));
    }

    [Fact]
    public void NextDouble_is_in_unit_interval()
    {
        var rng = new Pcg32(8UL, 8UL);
        for (int i = 0; i < 5000; i++)
        {
            double value = rng.NextDouble();
            Assert.True(value >= 0.0 && value < 1.0);
        }
    }

    [Fact]
    public void Chance_handles_extremes()
    {
        var rng = new Pcg32(3UL, 3UL);
        Assert.False(rng.Chance(0.0));
        Assert.False(rng.Chance(-1.0));
        Assert.True(rng.Chance(1.0));
        Assert.True(rng.Chance(2.0));
    }

    [Fact]
    public void Chance_matches_probability()
    {
        var rng = new Pcg32(11UL, 4UL);
        int hits = Enumerable.Range(0, 20000).Count(_ => rng.Chance(0.35));

        Assert.InRange(hits, 6600, 7400);
    }

    [Fact]
    public void PickWeighted_respects_weights_and_skips_zeros()
    {
        var rng = new Pcg32(21UL, 9UL);
        var weights = new List<double> { 0.0, 1.0, 3.0, -2.0 };
        var counts = new int[4];
        for (int i = 0; i < 40000; i++)
        {
            counts[rng.PickWeighted(weights)]++;
        }

        Assert.Equal(0, counts[0]);
        Assert.Equal(0, counts[3]);
        Assert.InRange(counts[2] / (double)counts[1], 2.7, 3.3);
    }

    [Fact]
    public void PickWeighted_returns_minus_one_when_all_weights_are_zero()
    {
        var rng = new Pcg32(1UL, 1UL);
        Assert.Equal(-1, rng.PickWeighted(new[] { 0.0, 0.0 }));
    }
}
