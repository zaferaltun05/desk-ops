using System.Text.Json;

namespace DeskOps.Core;

/// <summary>The file format for backup and for sharing setups.</summary>
public sealed class Bundle
{
    public string Format { get; set; } = "deskops";
    public int Version { get; set; } = 1;
    public List<Profile> Profiles { get; set; } = [];
    public List<FileRule> Rules { get; set; } = [];
    public List<Layout> Layouts { get; set; } = [];
    public List<Shortcut> Shortcuts { get; set; } = [];
    public List<ScheduleItem> Schedules { get; set; } = [];

    public IEnumerable<IItem> Items => [.. Profiles, .. Rules, .. Layouts, .. Shortcuts, .. Schedules];
}

public static class Transfer
{
    public const int MaxBytes = 5_000_000;

    public static Bundle Export(Store store) => new()
    {
        Profiles = store.All<Profile>(), Rules = store.All<FileRule>(), Layouts = store.All<Layout>(), Shortcuts = store.All<Shortcut>(), Schedules = store.All<ScheduleItem>(),
    };

    public static Bundle Read(string json)
    {
        Bundle b;
        try { b = Json.Read<Bundle>(json); }
        catch (Exception ex) when (ex is JsonException or NotSupportedException) { throw new DeskException("error.importInvalid"); }
        if (b.Format != "deskops") throw new DeskException("error.importInvalid");
        if (b.Version > 1) throw new DeskException("error.importNewer");
        try
        {
            if (b.Items.Count() > 1000 || b.Items.Any(i => i is null)) throw new DeskException("error.importInvalid");
            b.Layouts.ForEach(Validation.Check);
            b.Profiles.ForEach(Validation.Check);
            b.Rules.ForEach(Validation.Check);
            b.Shortcuts.ForEach(Validation.Check);
            b.Schedules.ForEach(Validation.Check);
        }
        catch (NullReferenceException) { throw new DeskException("error.importInvalid"); } // "items": null and similar
        return b;
    }

    /// <summary>
    /// Adds everything as new items with new ids; nothing that exists is replaced. Shortcuts and schedules arrive
    /// switched off and rules without permission to run unattended: a file from someone else must not start anything.
    /// </summary>
    public static int Import(Bundle b, Store store)
    {
        var ids = new Dictionary<string, string>();
        foreach (var item in b.Items) { var id = Ids.New(); ids[item.Id] = id; item.Id = id; }
        string New(string id) => ids.GetValueOrDefault(id, "");
        foreach (var p in b.Profiles) p.Layout = New(p.Layout);
        foreach (var s in b.Shortcuts) s.Enabled = false;
        foreach (var s in b.Schedules) s.Enabled = false;
        foreach (var a in b.Shortcuts.Select(s => s.Action).Concat(b.Schedules.Select(s => s.Action)))
            if (a.Kind is "profile" or "rule" or "layout") a.Value = New(a.Value);
        store.Together(() =>
        {
            b.Profiles.ForEach(store.Save); b.Rules.ForEach(store.Save); b.Layouts.ForEach(store.Save); b.Shortcuts.ForEach(store.Save); b.Schedules.ForEach(store.Save);
        });
        return ids.Count;
    }
}
