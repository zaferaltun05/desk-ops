using System.Text.Json;
using DeskOps.Core;

namespace DeskOps.Tests;

/// <summary>A temporary folder that goes away with the test.</summary>
public sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("deskops-test-").FullName;
    public string this[string name] => System.IO.Path.Combine(Path, name);
    public string File(string name, string text = "x", DateTime? modified = null)
    {
        var file = this[name];
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        System.IO.File.WriteAllText(file, text);
        if (modified is { } m) System.IO.File.SetLastWriteTimeUtc(file, m);
        return file;
    }
    public string[] Tree() => [.. Directory.EnumerateFiles(Path, "*", SearchOption.AllDirectories).Select(f => System.IO.Path.GetRelativePath(Path, f)).Order(StringComparer.Ordinal)];
    public void Dispose() { try { Directory.Delete(Path, true); } catch (IOException) { } }
}

/// <summary>Time that only moves when the test says so. Timers never fire by themselves.</summary>
public sealed class TestTime(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now = now;
    public TimerCallback? Timer;
    public override DateTimeOffset GetUtcNow() => Now;
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) { Timer = callback; return new Nothing(); }
    private sealed class Nothing : ITimer { public bool Change(TimeSpan a, TimeSpan b) => true; public void Dispose() { } public ValueTask DisposeAsync() => default; }
}

public sealed class TestHost(string folder) : IHost
{
    public List<(string Title, string Text)> Notes = [];
    public List<(string Id, KeyChord Keys)> Keys = [];
    public HashSet<string> Refuse = [];
    public string? Picked;
    public int Shown;
    public string Version => "test";
    public string DataFolder => folder;
    public void Post(string name, object data) { }
    public void Notify(string title, string text) => Notes.Add((title, text));
    public void ShowWindow() => Shown++;
    public void SettingsChanged() { }
    public Task<List<string>> SetHotkeysAsync(List<(string Id, KeyChord Keys)> keys) { Keys = keys; return Task.FromResult(keys.Where(k => Refuse.Contains(k.Keys.ToString())).Select(k => k.Id).ToList()); }
    public Task<string?> PickAsync(string kind, string name) => Task.FromResult(Picked);
}

/// <summary>The whole program without its window, on a real database file.</summary>
public sealed class Rig : IDisposable
{
    public readonly TempFolder Folder = new();
    public readonly TestTime Time = new(new(2026, 3, 10, 8, 0, 0, TimeSpan.Zero));
    public TestHost Host;
    public Store Store;
    public Desk Desk;

    public Rig() { (Host, Store, Desk) = Open(); }
    private (TestHost, Store, Desk) Open()
    {
        var host = new TestHost(Folder.Path);
        var store = new Store(Folder["desk.db"]);
        return (host, store, new Desk(store, host, new Autostart(Folder.Path, Environment.ProcessPath!), Time));
    }
    public void Restart() { Desk.Dispose(); Store.Dispose(); (Host, Store, Desk) = Open(); }

    public async Task<JsonElement> Call(string method, object? args = null) =>
        JsonSerializer.SerializeToElement(await Desk.CallAsync(method, JsonSerializer.SerializeToElement(args ?? new { }, Json.Options)), Json.Options);
    public Task Save(string kind, IItem item) => Call("item.save", new { kind, item = (object)item });
    public async Task<string> Fails(string method, object? args = null) => (await Assert.ThrowsAsync<DeskException>(() => Call(method, args))).Info.Key;
    public void Tick() => Time.Timer!(null);
    public void Dispose() { Desk.Dispose(); Store.Dispose(); Folder.Dispose(); }
}
