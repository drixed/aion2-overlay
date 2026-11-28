// aion2-overlay fork: new file (see FORK_CHANGES.md).
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AionDpsMeter.Timers.Modes;

/// <summary>A player of a PvP fight, named when the fight was kept (entity ids mean nothing after it).</summary>
public sealed record PvpPlayer(long Id, string Name, int ClassId, bool IsUser);

/// <summary>Everything one player hit another with one skill in a fight.</summary>
public sealed record PvpLine(long Attacker, long Victim, string Skill, string? Icon, long Total, int Hits, int Crits);

/// <summary>A PvP fight as the history keeps it: who hit whom with what, and the kills.</summary>
public sealed record PvpFightRecord(DateTime Start, DateTime End, List<PvpPlayer> Players, List<PvpLine> Lines, List<PvpKill> Kills)
{
    [JsonIgnore] public TimeSpan Duration => End - Start;

    [JsonIgnore] public PvpPlayer? Me => Players.FirstOrDefault(p => p.IsUser);

    public PvpPlayer? Player(long id) => Players.FirstOrDefault(p => p.Id == id);

    public string Name(long id) => Player(id)?.Name ?? $"Игрок {id}";

    /// <summary>Damage <paramref name="attacker"/> did to <paramref name="victim"/>; null is anyone.</summary>
    public long Damage(long? attacker, long? victim) => Of(attacker, victim).Sum(l => l.Total);

    /// <summary>What <paramref name="attacker"/> hit <paramref name="victim"/> (null: anyone) with, biggest first.</summary>
    public List<PvpSkillRow> Skills(long attacker, long? victim = null) =>
        Of(attacker, victim).GroupBy(l => l.Skill)
            .Select(g => new PvpSkillRow(g.Key, g.Sum(l => l.Total), g.Sum(l => l.Hits), g.Sum(l => l.Crits), g.Select(l => l.Icon).FirstOrDefault(i => i is not null)))
            .OrderByDescending(r => r.Total).ToList();

    /// <summary>Who hit <paramref name="victim"/> with what (only <paramref name="attacker"/> when given), biggest first.</summary>
    public List<PvpReceivedRow> From(long victim, long? attacker = null) =>
        Of(attacker, victim).GroupBy(l => (l.Attacker, l.Skill))
            .Select(g => new PvpReceivedRow(g.Key.Attacker, g.Key.Skill, g.Sum(l => l.Total), g.Sum(l => l.Hits), g.Select(l => l.Icon).FirstOrDefault(i => i is not null)))
            .OrderByDescending(r => r.Total).ToList();

    public int KillsBy(long id) => Kills.Count(k => k.KillerId == id);

    public int DeathsOf(long id) => Kills.Count(k => k.VictimId == id);

    /// <summary>The players I hit or who hit me, the one I fought most first.</summary>
    public List<long> Opponents() => Me is not { } me ? [] :
        Players.Where(p => p.Id != me.Id)
            .Select(p => (p.Id, Fought: Damage(me.Id, p.Id) + Damage(p.Id, me.Id)))
            .Where(x => x.Fought > 0).OrderByDescending(x => x.Fought).Select(x => x.Id).ToList();

    /// <summary>The duel a click opens: me against the player clicked (my own row: against my main opponent); a player I did
    /// not fight against everyone; an id the fight does not have (my id from the map before — it changes with every map) is me.</summary>
    public (long Side, long? Opponent) DuelFor(long clicked)
    {
        if (Me is not { } me) return (clicked, null);
        if (clicked == me.Id || Player(clicked) is null) return (me.Id, null);
        return Damage(me.Id, clicked) + Damage(clicked, me.Id) > 0 ? (me.Id, clicked) : (clicked, null);
    }

    private IEnumerable<PvpLine> Of(long? attacker, long? victim) =>
        Lines.Where(l => (attacker is null || l.Attacker == attacker) && (victim is null || l.Victim == victim));
}

/// <summary>
/// PvP fights kept on disk (pvp-history.json) for the history window's PvP tab: hits summed per attacker, victim and skill,
/// the players named. A fight is known by its start.
/// </summary>
public static class PvpArchive
{
    public const int Kept = 300;

    public static PvpFightRecord Build(IReadOnlyList<PvpHit> hits, IReadOnlyList<PvpKill> kills, Func<long, PvpPlayer> who)
    {
        var lines = hits.GroupBy(h => (h.AttackerId, h.VictimId, h.Skill))
            .Select(g => new PvpLine(g.Key.AttackerId, g.Key.VictimId, g.Key.Skill, g.Select(h => h.Icon).FirstOrDefault(i => i is not null),
                g.Sum(h => h.Damage), g.Count(), g.Count(h => h.Critical)))
            .ToList();
        var ids = hits.SelectMany(h => new[] { h.AttackerId, h.VictimId }).Concat(kills.SelectMany(k => new[] { k.KillerId, k.VictimId })).Distinct();
        var start = hits.Count > 0 ? hits.Min(h => h.At) : DateTime.MinValue;
        var end = hits.Count > 0 ? hits.Max(h => h.At) : start;
        return new PvpFightRecord(start, end, ids.Select(who).ToList(), lines, kills.ToList());
    }

    /// <summary>The kept fights with the fresh ones in (the fresh version of a fight wins), newest first, at most <see cref="Kept"/>.</summary>
    public static List<PvpFightRecord> Merge(IEnumerable<PvpFightRecord> kept, IEnumerable<PvpFightRecord> fresh)
    {
        var byStart = kept.ToDictionary(f => f.Start);
        foreach (var f in fresh) byStart[f.Start] = f;
        return byStart.Values.OrderByDescending(f => f.Start).Take(Kept).ToList();
    }

    public static string Serialize(IReadOnlyList<PvpFightRecord> fights) => JsonSerializer.Serialize(fights);

    public static List<PvpFightRecord> Parse(string json)
    {
        try { return JsonSerializer.Deserialize<List<PvpFightRecord>>(json) ?? []; }
        catch (JsonException) { return []; }
        catch (NotSupportedException) { return []; }
    }
}
