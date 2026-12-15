using System.Linq;
using Vendetta.Core.Model;
using Xunit;

namespace Vendetta.Core.Tests;

public class RivalTests
{
    [Fact]
    public void Hate_is_clamped_between_0_and_100()
    {
        var hate = new HateTable();
        hate.Add(ProtagonistSlot.P1, 150);
        hate.Add(ProtagonistSlot.P2, -20);

        Assert.Equal(100, hate.P1);
        Assert.Equal(0, hate.P2);
    }

    [Fact]
    public void Hate_is_tracked_per_protagonist_and_for_the_masked_player()
    {
        var hate = new HateTable();
        hate.Add(ProtagonistSlot.P1, 40);
        hate.Add(ProtagonistSlot.Masked, 70);

        Assert.Equal(40, hate.Get(ProtagonistSlot.P1));
        Assert.Equal(0, hate.Get(ProtagonistSlot.P2));
        Assert.Equal(70, hate.Highest);
    }

    [Fact]
    public void Decay_never_goes_below_zero()
    {
        var hate = new HateTable { P1 = 3, P2 = 50, Masked = 0 };
        hate.Decay(5);

        Assert.Equal(0, hate.P1);
        Assert.Equal(45, hate.P2);
        Assert.Equal(0, hate.Masked);
    }

    [Fact]
    public void Renown_stays_within_bounds()
    {
        var rival = new Rival();
        rival.AddRenown(1500);
        Assert.Equal(Rival.MaxRenown, rival.Renown);
        rival.AddRenown(-5000);
        Assert.Equal(0, rival.Renown);
    }

    [Fact]
    public void Memory_is_capped_and_keeps_first_contact_and_heaviest()
    {
        var rival = new Rival();
        rival.AddMemory(new MemoryEntry { Day = 1, Kind = MemoryKind.WoundedBy, Protagonist = ProtagonistSlot.P1, Weight = 3 }, 12);
        rival.AddMemory(new MemoryEntry { Day = 2, Kind = MemoryKind.KilledPlayer, Protagonist = ProtagonistSlot.P2, Weight = 5 }, 12);
        for (int day = 3; day < 40; day++)
        {
            MemoryKind kind = day % 2 == 0 ? MemoryKind.Fought : MemoryKind.Promoted;
            rival.AddMemory(new MemoryEntry { Day = day, Kind = kind, Weight = 1 }, 12);
        }

        Assert.Equal(12, rival.Memory.Count);
        Assert.Equal(1, rival.Memory[0].Day);
        Assert.Contains(rival.Memory, m => m.Kind == MemoryKind.KilledPlayer && m.Weight == 5);
        Assert.Equal(39, rival.Memory.Last().Day);
    }

    [Fact]
    public void Compaction_merges_the_oldest_memories_of_the_same_kind()
    {
        var rival = new Rival();
        rival.AddMemory(new MemoryEntry { Day = 1, Kind = MemoryKind.WoundedBy, Weight = 2 }, 3);
        rival.AddMemory(new MemoryEntry { Day = 2, Kind = MemoryKind.Fought, Weight = 4 }, 3);
        rival.AddMemory(new MemoryEntry { Day = 3, Kind = MemoryKind.Fled, Weight = 1 }, 3);
        rival.AddMemory(new MemoryEntry { Day = 4, Kind = MemoryKind.Fled, Weight = 3 }, 3);

        Assert.Equal(new[] { 1, 2, 4 }, rival.Memory.Select(m => m.Day));
    }

    [Fact]
    public void Heaviest_memory_prefers_the_most_recent_on_ties()
    {
        var rival = new Rival();
        rival.AddMemory(new MemoryEntry { Day = 1, Kind = MemoryKind.WoundedBy, Weight = 4 }, 12);
        rival.AddMemory(new MemoryEntry { Day = 5, Kind = MemoryKind.KilledPlayer, Weight = 4 }, 12);

        Assert.Equal(5, rival.HeaviestMemory()!.Day);
    }

    [Fact]
    public void A_rival_knows_the_player_only_through_a_memory_with_a_protagonist()
    {
        var rival = new Rival { IsOpeningBoss = true };
        rival.AddMemory(new MemoryEntry { Day = 0, Kind = MemoryKind.Promoted }, 12);
        Assert.False(rival.KnowsPlayer);

        rival.AddMemory(new MemoryEntry { Day = 3, Kind = MemoryKind.Fought, Protagonist = ProtagonistSlot.Masked }, 12);
        Assert.True(rival.KnowsPlayer);
    }

    [Fact]
    public void Name_shows_the_nickname_between_quotes()
    {
        var name = new RivalName { First = "Ricky", Nickname = "Deux-Doigts", Last = "Vasquez" };
        Assert.Equal("Ricky \"Deux-Doigts\" Vasquez", name.ToString());
        Assert.Equal("Ricky|Deux-Doigts|Vasquez", name.Key);
    }
}
