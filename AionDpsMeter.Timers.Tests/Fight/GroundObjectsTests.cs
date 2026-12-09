using AionDpsMeter.Timers.Fight;

namespace AionDpsMeter.Timers.Tests.Fight;

public class GroundObjectsTests
{
    private static readonly DateTime T0 = new(2026, 11, 29, 22, 19, 30);
    private const int ChillingWind = 15280242, FireWall = 15390032, HolyAura = 17150342, Fireball = 15010000, Blizzard = 15200140;
    private const long Boss = 20332;

    private static GroundObjects.Who Object(long id) => new(id, Named: false, IsUser: false, InParty: false, ClassId: 15);
    private static GroundObjects.Who Party(long id, int classId, bool user = false) => new(id, Named: true, IsUser: user, InParty: true, ClassId: classId);

    [Fact]
    public void A_wall_or_an_aura_on_the_ground_is_its_casters_damage()
    {
        // 29.11, Guardian Captain Raur: "Player_33619", "Player_21742", "Player_28502" (Chilling Wind, Fire Wall) and
        // "Player_25396" (Holy Aura) were objects of the party's Sorcerer and Cleric, each its own row for two seconds;
        // away from the fight the game sends no summon frame (41 36) for them
        var owners = new GroundObjects();
        GroundObjects.Who[] party = [Party(1, 15), Party(2, 17), Party(3, 18), Party(4, 14, user: true)]; // I was in the party, running by
        Assert.Equal(1, owners.OwnerOf(Object(33619), ChillingWind, Boss, party, T0));
        Assert.Equal(1, owners.OwnerOf(Object(21742), FireWall, Boss, party, T0));
        Assert.Equal(2, owners.OwnerOf(Object(25396) with { ClassId = 17 }, HolyAura, Boss, party, T0));
    }

    [Fact]
    public void With_two_of_the_class_in_the_party_the_one_hitting_that_target_owns_it()
    {
        // I am a Sorcerer too, but I was running by: only the other Sorcerer was hitting the boss
        var owners = new GroundObjects();
        GroundObjects.Who[] party = [Party(1, 15), Party(9, 15, user: true)];
        owners.Hit(1, Boss, T0.AddSeconds(-3));
        owners.Hit(9, 777, T0.AddSeconds(-2));
        Assert.Equal(1, owners.OwnerOf(Object(33619), ChillingWind, Boss, party, T0));
    }

    [Fact]
    public void No_owner_when_it_cannot_be_told()
    {
        var owners = new GroundObjects();
        GroundObjects.Who[] two = [Party(1, 15), Party(9, 15, user: true)];
        Assert.Null(owners.OwnerOf(Object(33619), ChillingWind, Boss, two, T0));                       // two Sorcerers, neither on it
        Assert.Null(owners.OwnerOf(Object(33619), ChillingWind, Boss, [Party(3, 18)], T0));             // no Sorcerer in the party
        Assert.Null(owners.OwnerOf(Object(33619), Fireball, Boss, [Party(1, 15)], T0));                 // a player's own skill
        Assert.Null(owners.OwnerOf(Object(33619) with { Named = true }, ChillingWind, Boss, [Party(1, 15)], T0)); // a named player
        Assert.Null(owners.OwnerOf(Object(33619) with { InParty = true }, ChillingWind, Boss, [Party(1, 15)], T0)); // a party member
    }

    [Fact]
    public void While_the_meter_does_not_know_who_I_am_nobody_is_taken_for_an_object()
    {
        // 09.12, Isolation Specialist Rahu: the meter restarted in the dungeon, I was unnamed ("Player_8523") and cast Blizzard;
        // taken for an object of the force's Sorcerer, my 723 hits and all after went to "Sassy" (summon 8523 → owner 9232)
        var owners = new GroundObjects();
        GroundObjects.Who[] force = [Party(9232, 15), Party(2, 17)];                 // nobody is me yet
        Assert.Null(owners.OwnerOf(Object(8523), Blizzard, Boss, force, T0));
        Assert.Equal(9232, owners.OwnerOf(Object(8523), Blizzard, Boss, [.. force, Party(1, 11, user: true)], T0));
    }

    [Fact]
    public void A_hitter_that_used_its_own_skills_is_a_player_not_an_object()
    {
        var owners = new GroundObjects();
        GroundObjects.Who[] party = [Party(1, 15), Party(9, 11, user: true)];
        owners.UsedOwnSkill(8523);                                                       // a Fireball from that id before
        Assert.Null(owners.OwnerOf(Object(8523), Blizzard, Boss, party, T0));
    }

    [Fact]
    public void A_hit_long_ago_does_not_count_as_hitting_that_target()
    {
        var owners = new GroundObjects();
        GroundObjects.Who[] party = [Party(1, 15), Party(9, 15, user: true)];
        owners.Hit(1, Boss, T0.AddMinutes(-2));
        Assert.Null(owners.OwnerOf(Object(33619), ChillingWind, Boss, party, T0));
    }
}
