using AionDpsMeter.Timers.Modes;

namespace AionDpsMeter.Timers.Tests.Modes;

public class PvpArchiveTests
{
    private static readonly DateTime T0 = new(2026, 11, 29, 20, 0, 0);
    private const long Me = 1, Foe = 2, Other = 3;

    private static PvpHit Hit(long attacker, long victim, string skill, long damage, double atSeconds, bool crit = false) =>
        new(attacker, victim, skill.Length, skill, damage, crit, T0.AddSeconds(atSeconds), Mine: attacker == Me || victim == Me, Icon: "/" + skill);

    private static PvpPlayer Who(long id) => id switch
    {
        Me => new PvpPlayer(Me, "DRIXED", 15, true),
        Foe => new PvpPlayer(Foe, "dxrk", 11, false),
        _ => new PvpPlayer(id, $"Игрок {id}", 0, false),
    };

    private static PvpFightRecord Duel() => PvpArchive.Build(
        [
            Hit(Me, Foe, "Испепеление", 3_000, 0, crit: true),
            Hit(Me, Foe, "Испепеление", 2_000, 1),
            Hit(Me, Foe, "Огненная стрела", 1_000, 2),
            Hit(Foe, Me, "Рывок", 4_000, 3),
            Hit(Other, Foe, "Стрела", 500, 4),
            Hit(Other, Me, "Стрела", 700, 7),
        ],
        [new PvpKill(Me, Foe, "Испепеление", "/Испепеление", T0.AddSeconds(7))],
        Who);

    [Fact]
    public void A_fight_keeps_who_hit_whom_with_what_and_the_names()
    {
        var f = Duel();
        Assert.Equal(T0, f.Start);
        Assert.Equal(TimeSpan.FromSeconds(7), f.Duration);
        Assert.Equal("DRIXED", f.Me!.Name);
        Assert.Equal("dxrk", f.Name(Foe));
        Assert.Equal(6_000, f.Damage(Me, Foe));
        Assert.Equal(4_700, f.Damage(null, Me));
        Assert.Equal([new PvpSkillRow("Испепеление", 5_000, 2, 1, "/Испепеление"), new PvpSkillRow("Огненная стрела", 1_000, 1, 0, "/Огненная стрела")],
            f.Skills(Me, Foe));
        Assert.Equal([new PvpReceivedRow(Foe, "Рывок", 4_000, 1, "/Рывок"), new PvpReceivedRow(Other, "Стрела", 700, 1, "/Стрела")], f.From(Me));
        Assert.Equal(1, f.KillsBy(Me));
        Assert.Equal(1, f.DeathsOf(Foe));
    }

    [Fact]
    public void Opponents_are_the_players_I_fought_most_first()
    {
        Assert.Equal([Foe, Other], Duel().Opponents());
    }

    [Fact]
    public void Kept_fights_survive_a_restart_newest_first()
    {
        var older = Duel();
        var newer = older with { Start = T0.AddMinutes(5), End = T0.AddMinutes(6) };
        var kept = PvpArchive.Merge([older], [newer, older]);
        Assert.Equal([newer.Start, older.Start], kept.Select(f => f.Start));

        var back = PvpArchive.Parse(PvpArchive.Serialize(kept));
        Assert.Equal(2, back.Count);
        Assert.Equal(6_000, back[1].Damage(Me, Foe));
        Assert.Equal("dxrk", back[1].Name(Foe));
        Assert.Single(back[1].Kills);
        Assert.Empty(PvpArchive.Parse("не json"));
    }

    [Fact]
    public void A_finished_fight_of_mine_is_handed_out_once_for_the_history()
    {
        var log = new PvpLog(TimeSpan.FromSeconds(30));
        log.Add(Hit(Me, Foe, "Испепеление", 3_000, 0));
        Assert.Empty(log.TakeFinished(T0.AddSeconds(10)));             // still going
        var done = log.TakeFinished(T0.AddSeconds(40));
        Assert.Single(done);
        Assert.Single(done[0].Hits);
        Assert.Empty(log.TakeFinished(T0.AddSeconds(50)));             // not twice
        Assert.True(log.View(T0.AddSeconds(50)).HasFight);             // still shown until the next one
    }

    [Fact]
    public void A_new_fight_keeps_the_last_one_for_the_history_and_others_fights_are_not_kept()
    {
        var log = new PvpLog(TimeSpan.FromSeconds(30));
        log.Add(Hit(Other, Foe, "Стрела", 500, 0));                     // not mine
        log.Add(Hit(Me, Foe, "Испепеление", 3_000, 100));               // a new fight: the old one was not mine
        log.Add(Hit(Foe, Me, "Рывок", 1_000, 200));                     // and another: the previous one waits
        var done = log.TakeFinished(T0.AddSeconds(201));
        Assert.Single(done);
        Assert.Equal(3_000, done[0].Hits[0].Damage);

        log.Clear();                                                    // "сбросить бой": the fight goes to the history too
        Assert.Equal(1_000, Assert.Single(log.TakeFinished(T0.AddSeconds(202))).Hits[0].Damage);
    }

    [Fact]
    public void A_kill_names_who_helped_most_damage_first()
    {
        // 29.11: "Muku → PEIIkO" — who else hit the victim in the 10 s before the death helped
        var log = new PvpLog(TimeSpan.FromSeconds(30));
        log.Add(Hit(Other, Foe, "Стрела", 500, 0));          // too long before the death: no help
        log.Add(Hit(4, Foe, "Удар", 900, 12));
        log.Add(Hit(Other, Foe, "Стрела", 1_200, 14));
        log.Add(Hit(Me, Foe, "Испепеление", 3_000, 15));      // the killing blow
        log.Died(Foe, T0.AddSeconds(16));
        var kill = Assert.Single(log.Kills());
        Assert.Equal(Me, kill.KillerId);
        Assert.Equal([Other, 4L], kill.Assists!);
    }

    [Fact]
    public void A_click_opens_my_duel_with_that_player_or_mine_with_my_main_opponent()
    {
        var f = Duel();
        Assert.Equal((Me, (long?)Foe), f.DuelFor(Foe));                 // a player I fought: me against them
        Assert.Equal((Me, (long?)null), f.DuelFor(Me));                 // my row: me against my main opponent
        // 29.11: "Игрок 11336 против всех игроков, 0 vs 0" — my id from the map before is not in this fight: it is me
        Assert.Equal((Me, (long?)null), f.DuelFor(11336));
    }

    [Fact]
    public void A_player_I_did_not_fight_shows_against_everyone()
    {
        var f = PvpArchive.Build([Hit(Me, Foe, "Удар", 100, 0), Hit(Other, 4, "Стрела", 500, 1)], [], Who);
        Assert.Equal((Other, (long?)null), f.DuelFor(Other));
    }

    [Fact]
    public void On_exit_the_fight_still_going_is_kept()
    {
        var log = new PvpLog(TimeSpan.FromSeconds(30));
        log.Add(Hit(Me, Foe, "Испепеление", 3_000, 0));
        Assert.Single(log.TakeFinished(T0.AddSeconds(1), all: true));
    }
}
