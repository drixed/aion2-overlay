using AionDpsMeter.Timers.Fight;

namespace AionDpsMeter.Timers.Tests.Fight;

public class BossFightTests
{
    private static readonly IReadOnlyDictionary<int, int> NoOverrides = new Dictionary<int, int>();

    [Fact]
    public void A_camp_guard_gets_no_card_but_a_boss_named_guardian_and_ordinary_mobs_do()
    {
        // 29.11: "Western Camp Skyway Guardian" (not a boss) took the card above the PvP fight
        Assert.False(BossFight.CardFor("Western Camp Skyway Guardian", isBoss: false, allTargets: true));
        Assert.False(BossFight.CardFor("Elyos Guard", isBoss: false, allTargets: true));
        Assert.True(BossFight.CardFor("Guardian Lord Nahma", isBoss: true, allTargets: true));
        Assert.True(BossFight.CardFor("Guardian Lord Nahma", isBoss: true, allTargets: false));
        Assert.True(BossFight.CardFor("Spiky Kerub", isBoss: false, allTargets: true));
        Assert.False(BossFight.CardFor("Spiky Kerub", isBoss: false, allTargets: false));
        Assert.True(BossFight.CardFor("Vanguard Scout", isBoss: false, allTargets: true));   // "guard" inside a word is no guard
    }

    [Fact]
    public void Time_to_kill_is_remaining_hp_over_party_dps()
    {
        var f = BossFight.Build("Pinopi", 650_000, 1_200_000, 10_000, TimeSpan.FromSeconds(57), null);
        Assert.Equal(TimeSpan.FromSeconds(65), f.ToKill);
        Assert.InRange(f.HpPercent, 54.16, 54.17);
    }

    [Fact]
    public void No_dps_no_hp_or_an_absurd_estimate_shows_nothing()
    {
        Assert.Null(BossFight.Build("B", 650_000, 1_200_000, 0, TimeSpan.Zero, null).ToKill);
        Assert.Null(BossFight.Build("B", 0, 1_200_000, 10_000, TimeSpan.Zero, null).ToKill);
        Assert.Null(BossFight.Build("B", 1_000_000_000, 1_000_000_000, 1, TimeSpan.Zero, null).ToKill);
        Assert.Equal(0, BossFight.Build("B", 5, 0, 1, TimeSpan.Zero, null).HpPercent);
    }

    [Fact]
    public void The_first_moments_of_a_fight_give_no_estimate()
    {
        // Upstream's party DPS is damage / duration: right after the first hit the duration is 0 and the DPS infinite.
        Assert.Null(BossFight.Build("B", 650_000, 1_200_000, double.PositiveInfinity, TimeSpan.Zero, null).ToKill);
        Assert.Null(BossFight.Build("B", 650_000, 1_200_000, double.NaN, TimeSpan.Zero, null).ToKill);
        Assert.Null(BossFight.Build("B", 650_000, 1_200_000, 500_000, TimeSpan.FromSeconds(1), null).ToKill);
        Assert.NotNull(BossFight.Build("B", 650_000, 1_200_000, 10_000, BossFight.MinimumSample, null).ToKill);
    }

    [Fact]
    public void A_long_solo_fight_still_gets_an_estimate()
    {
        // The screenshot: Blue Wave Kelpina, 99.38M HP left at 5.67K/s — almost five hours, not "—".
        var f = BossFight.Build("Kelpina", 99_380_000, 126_320_000, 5_670, TimeSpan.FromSeconds(105), null);
        Assert.Equal(TimeSpan.FromSeconds(17_528), f.ToKill);
    }

    [Fact]
    public void Enrage_counts_down_from_the_fight_start()
    {
        var f = BossFight.Build("B", 1, 2, 1, TimeSpan.FromSeconds(57), BossFight.DefaultEnrage);
        Assert.Equal(new TimeSpan(0, 4, 3), f.ToEnrage); // the screenshot: 0:57 into the fight, 4:03 to enrage
        Assert.False(f.Enraged);

        var late = BossFight.Build("B", 1, 2, 1, TimeSpan.FromSeconds(310), BossFight.DefaultEnrage);
        Assert.Equal(TimeSpan.Zero, late.ToEnrage);
        Assert.True(late.Enraged);
    }

    [Fact]
    public void Enrage_timer_comes_from_overrides_then_boss_kind()
    {
        var overrides = new Dictionary<int, int> { [2900001] = 420, [2900002] = 0 };
        Assert.Equal(TimeSpan.FromMinutes(7), BossFight.EnrageFor(2900001, isBoss: true, isFieldBoss: false, overrides));
        Assert.Null(BossFight.EnrageFor(2900002, isBoss: true, isFieldBoss: false, overrides));
        Assert.Null(BossFight.EnrageFor(2400800, isBoss: true, isFieldBoss: true, NoOverrides));
        Assert.Equal(TimeSpan.FromMinutes(5), BossFight.EnrageFor(2900003, isBoss: true, isFieldBoss: false, NoOverrides));
        Assert.Null(BossFight.EnrageFor(2100001, isBoss: false, isFieldBoss: false, NoOverrides)); // ordinary target: no enrage
    }
}
