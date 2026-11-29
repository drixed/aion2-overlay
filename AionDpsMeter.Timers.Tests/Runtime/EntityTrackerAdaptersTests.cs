using AionDpsMeter.Services.Services.Entity;
using AionDpsMeter.Timers.Runtime;
using Microsoft.Extensions.Logging.Abstractions;

namespace AionDpsMeter.Timers.Tests.Runtime;

public class EntityTrackerAdaptersTests
{
    private static readonly NullLogger<EntityTrackerServerContext> Log = NullLogger<EntityTrackerServerContext>.Instance;

    [Fact]
    public void A_server_missing_from_upstreams_table_stays_zero_even_in_a_party()
    {
        // EU server ids are not in RATmeter's ServerMap: the name is empty. Party data would give a raw id, but using it
        // would split the timers every time the player joins a party.
        var entities = new EntityTracker();
        entities.SetSessionPlayerName(10, "Me", 0, "", isUser: true);
        entities.GetPlayerEntity(10)!.ServerId = 3001;

        Assert.Equal(0, new EntityTrackerServerContext(entities, Log).CurrentServerId);
    }

    [Fact]
    public void My_server_is_the_one_the_map_entry_names_not_the_party_data()
    {
        // 29.11: both characters entered maps on server 1309 (HIT), but the party data and the restored profile said MES:
        // the boss timers went to "MES" after a restart and to "HIT" after a map entry, half of them out of sight
        var entities = new EntityTracker();
        entities.SetSessionPlayerName(10, "DROXARED", 0, "MES", isUser: true);
        entities.SetOwnServer("HIT");
        Assert.Equal(1009, new EntityTrackerServerContext(entities, Log).CurrentServerId);
    }

    [Fact]
    public void Before_a_map_entry_the_restored_profile_does_not_replace_the_kept_server()
    {
        using var dir = new TempDir();
        var file = dir.File("last-server.txt");
        File.WriteAllText(file, "1009");
        var entities = new EntityTracker();
        entities.SetSessionPlayerName(10, "DROXARED", 0, "MES", isUser: true);   // named from the profile after a restart
        Assert.Equal(1009, new EntityTrackerServerContext(entities, Log, file).CurrentServerId);
        Assert.Equal("1009", File.ReadAllText(file));
    }

    [Fact]
    public void The_last_server_is_known_right_after_a_restart()
    {
        // 29.11: after a restart the boss tiles showed "—" until the game named the character: the server was only in
        // memory, and the kept timers are filed by server
        using var dir = new TempDir();
        var file = dir.File("last-server.txt");
        var entities = new EntityTracker();
        entities.SetSessionPlayerName(10, "Me", 0, "ISR", isUser: true);
        Assert.Equal(2001, new EntityTrackerServerContext(entities, Log, file).CurrentServerId);

        Assert.Equal(2001, new EntityTrackerServerContext(new EntityTracker(), Log, file).CurrentServerId);
    }

    [Fact]
    public void A_solo_players_server_comes_from_the_server_name()
    {
        // Upstream only sets ServerName for the user's own character; ServerId stays 0 outside a party.
        var entities = new EntityTracker();
        entities.SetSessionPlayerName(10, "Me", 0, "ISR", isUser: true);

        Assert.Equal(2001, new EntityTrackerServerContext(entities, Log).CurrentServerId);
    }

    [Fact]
    public void After_a_character_switch_the_newest_character_counts()
    {
        var entities = new EntityTracker();
        entities.SetSessionPlayerName(10, "Old", 0, "ISR", isUser: true);
        Thread.Sleep(30);
        entities.SetSessionPlayerName(20, "New", 0, "TRI", isUser: true);

        Assert.Equal(2003, new EntityTrackerServerContext(entities, Log).CurrentServerId);
    }

    [Fact]
    public void No_character_yet_means_server_zero()
    {
        Assert.Equal(0, new EntityTrackerServerContext(new EntityTracker(), Log).CurrentServerId);
    }

    [Fact]
    public void European_servers_have_names_so_boss_timers_are_kept_per_server()
    {
        // Seen on EU (Nov 2026): the played character's server id 1308 was not in RATmeter's table.
        Assert.Equal("MES", AionDpsMeter.Core.Data.ServerMap.GetName(1308));   // Meslamtaeda, Elyos
        Assert.Equal("ZIK", AionDpsMeter.Core.Data.ServerMap.GetName(2302));   // Zikel, Asmodians
        Assert.Equal("SIE", AionDpsMeter.Core.Data.ServerMap.GetName(1001));   // upstream's own entries stay
    }

    [Fact]
    public void A_players_class_follows_the_skills_they_use()
    {
        // Nov 2026: a Gladiator and a Chanter showed as Sorcerers — a class taken over from a wrong party link was kept for good,
        // the first class won and their own hits never corrected it
        var entities = new EntityTracker();
        var sorcerer = new AionDpsMeter.Core.Models.CharacterClass { Id = 15, Name = "Sorcerer" };
        var gladiator = new AionDpsMeter.Core.Models.CharacterClass { Id = 11, Name = "Gladiator" };
        entities.GetOrCreateSessionPlayer(4431).CharacterClass = sorcerer;   // taken over from a party link, no hit of its own
        Assert.Equal(11, entities.GetOrCreateSessionPlayer(4431, gladiator).CharacterClass!.Id);
        Assert.Equal(11, entities.GetOrCreateSessionPlayer(4431).CharacterClass!.Id);   // no class given: the known one stays
    }
}

