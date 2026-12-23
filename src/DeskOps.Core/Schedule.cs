using System.Globalization;

namespace DeskOps.Core;

public static class Schedule
{
    /// <summary>The next start after the given moment, or null when there is none.</summary>
    public static DateTimeOffset? Next(ScheduleItem s, DateTimeOffset after, TimeZoneInfo zone)
    {
        if (s.Kind == "start") return null;
        if (s.Kind == "interval") return after.AddMinutes(s.Minutes);
        var time = TimeOnly.ParseExact(s.Time, "HH:mm", CultureInfo.InvariantCulture);
        if (s.Kind == "once")
        {
            var at = Moment(DateOnly.ParseExact(s.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture).ToDateTime(time), zone);
            return at > after ? at : null;
        }
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(after, zone).DateTime);
        for (var i = 0; i <= 8; i++, day = day.AddDays(1))
        {
            if (s.Kind == "weekly" && !s.Days.Contains(day.DayOfWeek)) continue;
            var next = Moment(day.ToDateTime(time), zone);
            if (next > after) return next;
        }
        return null;
    }

    private static DateTimeOffset Moment(DateTime local, TimeZoneInfo zone)
    {
        // Clocks go forward: 02:30 does not exist, so the first valid minute after it counts.
        while (zone.IsInvalidTime(local)) local = local.AddMinutes(1);
        // Clocks go back: 02:30 happens twice; the first one (larger offset) counts.
        return new(local, zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local));
    }
}

/// <summary>
/// Decides when schedules are due. The next moment is written to disk, so a time that passed while the program
/// was closed or the computer slept is noticed: it runs late or is recorded as missed, as the user chose.
/// </summary>
public sealed class Scheduler(Store store, TimeZoneInfo zone, Action<ScheduleItem> due, Action<ScheduleItem, DateTimeOffset> missed)
{
    /// <summary>Up to this delay a start still counts as on time.</summary>
    public static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(2);
    private readonly Lock _gate = new();
    private readonly Dictionary<string, (ScheduleItem Item, string Signature, DateTimeOffset? Next)> _entries = [];

    private sealed record Saved(string Signature, DateTimeOffset? Next);

    public DateTimeOffset? NextOf(string id) { lock (_gate) return _entries.TryGetValue(id, out var e) ? e.Next : null; }

    /// <summary>Takes over the current list. An unchanged schedule keeps its planned moment.</summary>
    public void Load(IEnumerable<ScheduleItem> items, DateTimeOffset now)
    {
        lock (_gate)
        {
            var old = _entries.Keys.ToHashSet();
            foreach (var item in items.Where(i => i.Enabled))
            {
                old.Remove(item.Id);
                var signature = Json.Write(new { item.Kind, item.Date, item.Time, item.Days, item.Minutes });
                if (_entries.TryGetValue(item.Id, out var known) && known.Signature == signature) { _entries[item.Id] = (item, signature, known.Next); continue; }
                var saved = store.Setting(Key(item.Id)) is { } json ? Json.Read<Saved>(json) : null;
                Set(item, signature, saved?.Signature == signature ? saved.Next : Schedule.Next(item, now, zone));
            }
            foreach (var id in old) { _entries.Remove(id); store.SetSetting(Key(id), null); }
        }
    }

    public void Tick(DateTimeOffset now)
    {
        var ready = new List<(ScheduleItem Item, DateTimeOffset At)>();
        lock (_gate)
            foreach (var (item, signature, next) in _entries.Values.ToList())
                if (next <= now)
                {
                    ready.Add((item, next.Value));
                    // Several missed starts count as one; the next is planned from now.
                    Set(item, signature, Schedule.Next(item, now, zone));
                }
        foreach (var (item, at) in ready)
            if (now - at <= Tolerance || item.CatchUp) due(item); else missed(item, at);
    }

    /// <summary>Schedules that belong to the start of DeskOps.</summary>
    public void Started()
    {
        List<ScheduleItem> items;
        lock (_gate) items = [.. _entries.Values.Select(e => e.Item).Where(i => i.Kind == "start")];
        foreach (var item in items) due(item);
    }

    private void Set(ScheduleItem item, string signature, DateTimeOffset? next)
    {
        _entries[item.Id] = (item, signature, next);
        store.SetSetting(Key(item.Id), Json.Write(new Saved(signature, next)));
    }
    private static string Key(string id) => "next:" + id;
}
