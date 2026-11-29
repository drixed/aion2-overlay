using AionDpsMeter.Core.Data;
using AionDpsMeter.Services.Services.Entity;
using Microsoft.Extensions.Logging;

namespace AionDpsMeter.Timers.Runtime;

// EntityTracker uses plain dictionaries written by the packet thread; reads from here can race, so they are
// guarded and simply retried on the next tick.

/// <summary>
/// The user's server, from the server name upstream sets for its own character (ServerId is only filled in through
/// party data, so solo players would always read 0). After a character switch several players carry IsUser; the
/// newest one is the character being played.
/// </summary>
/// <param name="lastServerFile">aion2-overlay fork: where the last known server is kept, so right after a restart (before
/// the game names the character) the boss timers kept for that server show; null keeps it in memory only.</param>
public sealed class EntityTrackerServerContext(EntityTracker entities, ILogger<EntityTrackerServerContext> logger, string? lastServerFile = null) : IServerContext
{
    private int last = ReadLast(lastServerFile);
    private bool reported;

    private static int ReadLast(string? file)
    {
        try { return file is not null && File.Exists(file) && int.TryParse(File.ReadAllText(file).Trim(), out var id) ? id : 0; }
        catch (Exception) { return 0; }
    }

    private void KeepLast(int id)
    {
        if (id == last || lastServerFile is null) return;
        try { File.WriteAllText(lastServerFile, id.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        catch (Exception) { }
    }

    public int CurrentServerId
    {
        get
        {
            try
            {
                var user = entities.PlayerEntities
                    .Where(p => p.IsUser && p.ServerName.Length > 0)
                    .MaxBy(p => p.CreatedAt);
                if (user is null && !reported && entities.PlayerEntities.FirstOrDefault(p => p.IsUser) is { } unnamed)
                {
                    // Seen on EU: the server id is not in RATmeter's table, so the name stays empty.
                    reported = true;
                    logger.LogInformation(
                        "Played character's server is not in RATmeter's server table (party server id {ServerId}); boss timers use one shared group",
                        unnamed.ServerId);
                }
                // the map entry's word first: the party data and the restored profile named another server (Nov 2026)
                // the rest only while no server is known at all (it never replaces the kept one)
                var id = entities.OwnServerName is { Length: > 0 } own ? IdOf(own) : last == 0 && user is not null ? IdOf(user.ServerName) : 0;
                if (id != 0)
                {
                    KeepLast(id);
                    last = id;
                }
            }
            catch (Exception) { }
            return last;
        }
    }

    /// <summary>Server abbreviations repeat across regions; the lowest id is picked so a name always maps to one id.</summary>
    private static int IdOf(string serverName) =>
        ServerMap.Servers.Where(kv => kv.Value == serverName).Select(kv => kv.Key).DefaultIfEmpty(0).Min();
}

public sealed class EntityTrackerHpSource(EntityTracker entities) : IMobHpSource
{
    public IReadOnlyList<MobHp> Snapshot() =>
        entities.TargetEntities.Select(m => new MobHp(m.Id, m.MobCode, m.HpTotal, m.HpCurrent)).ToList();
}
