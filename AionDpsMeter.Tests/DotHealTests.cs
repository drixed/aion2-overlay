using AionDpsMeter.Services.PacketProcessing.Fork;
using AionDpsMeter.Services.PacketProcessing.Processors;
using AionDpsMeter.Services.PacketProcessing.Routing;
using AionDpsMeter.Services.Services.Entity;
using Microsoft.Extensions.Logging.Abstractions;

namespace AionDpsMeter.Tests;

// aion2-overlay fork: the Cleric's Absolution on the party, captured on 20.12 (a boss fight the meter showed as PvP)
public sealed class DotHealTests
{
    private const int Cleric = 2985, Me = 4301;

    private static (List<HealEvent> Heals, List<RawHit> Hits) Run(string hex)
    {
        List<HealEvent> heals = [];
        List<RawHit> hits = [];
        void OnHeal(HealEvent h) { if (h.CasterId == Cleric && h.TargetId == Me) heals.Add(h); }
        void OnHit(RawHit h) { if (h.ActorId == Cleric && h.TargetId == Me) hits.Add(h); }
        CombatFeed.Heal += OnHeal;
        CombatFeed.Hit += OnHit;
        try
        {
            new DotDamagePacketProcessor(new EntityTracker(), null!, NullLogger<DotDamagePacketProcessor>.Instance)
                .Process(new Packet { Data = Convert.FromHexString(hex) });
        }
        finally
        {
            CombatFeed.Heal -= OnHeal;
            CombatFeed.Hit -= OnHit;
        }
        return (heals, hits);
    }

    [Fact]
    public void ATickWithTheRestOfTheEffectCountsOnlyTheTick()
    {
        // 1552 left in the effect, 776 healed now: the health in the next packet rose by 776
        var (heals, hits) = Run("190538cd210ba917fe06eb810e67900c880638d30701");

        Assert.Equal(776, Assert.Single(heals).Amount);
        Assert.Empty(hits);
    }

    [Fact]
    public void TheLastTickHasOnlyItsAmount()
    {
        var (heals, hits) = Run("170538cd210aa917fe06eb810e67880638d30701");

        Assert.Equal(776, Assert.Single(heals).Amount);
        Assert.Empty(hits);
    }
}
