using System.Collections.Generic;
using Vendetta.Core.Randomness;
using Xunit;

namespace Vendetta.Core.Tests;

public class RngSetTests
{
    [Fact]
    public void Drawing_from_one_stream_does_not_shift_another()
    {
        var untouched = new RngSet(777UL);
        var busy = new RngSet(777UL);

        for (int i = 0; i < 50; i++)
        {
            busy[RngStream.Genesis].NextUInt();
        }

        for (int i = 0; i < 20; i++)
        {
            Assert.Equal(untouched[RngStream.DailyTick].NextUInt(), busy[RngStream.DailyTick].NextUInt());
        }
    }

    [Fact]
    public void Capture_and_restore_resume_every_stream()
    {
        var original = new RngSet(31337UL);
        original[RngStream.Genesis].NextUInt();
        original[RngStream.Director].NextUInt();
        original[RngStream.Director].NextUInt();

        SortedDictionary<string, RngStreamState> snapshot = original.Capture();
        RngSet restored = RngSet.Restore(31337UL, snapshot);

        Assert.Equal(original[RngStream.Genesis].NextUInt(), restored[RngStream.Genesis].NextUInt());
        Assert.Equal(original[RngStream.Director].NextUInt(), restored[RngStream.Director].NextUInt());
        Assert.Equal(original[RngStream.Names].NextUInt(), restored[RngStream.Names].NextUInt());
    }

    [Fact]
    public void Capture_lists_streams_by_name()
    {
        var set = new RngSet(1UL);
        set[RngStream.Director].NextUInt();
        set[RngStream.Genesis].NextUInt();

        SortedDictionary<string, RngStreamState> snapshot = set.Capture();

        Assert.Equal(new[] { "Director", "Genesis" }, snapshot.Keys);
    }
}
