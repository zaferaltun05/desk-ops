using System.Collections.Concurrent;
using System.Text.Json;

namespace DeskOps.Core;

/// <summary>What the core needs from the window program.</summary>
public interface IHost
{
    string Version { get; }
    string DataFolder { get; }
    void Post(string name, object data);
    void Notify(string title, string text);
    void ShowWindow();
    void SettingsChanged();
    /// <summary>Registers these keys instead of all earlier ones and returns the ids that Windows refused.</summary>
    Task<List<string>> SetHotkeysAsync(List<(string Id, KeyChord Keys)> keys);
    Task<string?> PickAsync(string kind, string name);
}

/// <summary>The program without its window: answers calls from the page, shortcuts, schedules and the tray menu.</summary>
public sealed class Desk : IDisposable
{
    private readonly Store _store;
    private readonly IHost _host;
    private readonly Autostart _autostart;
    private readonly TimeProvider _time;
    private readonly Scheduler _scheduler;
    private readonly ITimer _timer;
    private readonly SemaphoreSlim _files = new(1);
    private readonly SemaphoreSlim _keysGate = new(1);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _active = new();
    private readonly ConcurrentDictionary<string, Plan> _plans = new();
    private volatile List<string> _refusedKeys = [];
    private volatile bool _recording;
    private List<(nint Handle, Rect Bounds, string State)> _before = [];
    private Bundle? _import;
    private bool _disposed;

    public Desk(Store store, IHost host, Autostart autostart, TimeProvider? time = null)
    {
        (_store, _host, _autostart, _time) = (store, host, autostart, time ?? TimeProvider.System);
        Rules.Settle(store);
        foreach (var run in store.Runs().Where(r => r.Status == "running")) store.AddRun(run.Id, run.Kind, run.Name, run.Trigger, run.Started, "failed", [new("failed", run.Name, Message.Of("error.interrupted"))]);
        store.Prune();
        _scheduler = new(store, _time.LocalTimeZone, s => _ = RunAsync(s.Action, "schedule", s.Name), Missed);
        _timer = _time.CreateTimer(_ => Tick(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Called once the window can register keys.</summary>
    public async Task StartAsync()
    {
        _scheduler.Load(_store.All<ScheduleItem>(), _time.GetUtcNow());
        await RegisterAsync();
        if (!Paused) _scheduler.Started();
        _timer.Change(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    // ---- settings --------------------------------------------------------------------------------

    private static readonly Dictionary<string, string[]> Allowed = new() { ["language"] = ["auto", "en", "tr"], ["theme"] = ["auto", "light", "dark"], ["closeToTray"] = ["true", "false"], ["welcomed"] = ["true", "false"] };
    public string Setting(string key) => _store.Setting(key) ?? (key is "closeToTray" ? "true" : key is "welcomed" ? "false" : key == "language" ? "en" : "auto");
    public bool Paused => _store.Setting("paused") == "true";
    public bool Busy => !_active.IsEmpty;

    public async Task SetPausedAsync(bool on)
    {
        _store.SetSetting("paused", on ? "true" : "false");
        await RegisterAsync();
        _host.SettingsChanged();
        Changed();
    }

    private void Changed() => _host.Post("changed", new { });
    private void Tick() { if (!Paused && !_disposed) _scheduler.Tick(_time.GetUtcNow()); }

    private async Task RegisterAsync()
    {
        await _keysGate.WaitAsync();
        try
        {
            var keys = Paused || _recording ? [] : _store.All<Shortcut>().Where(s => s.Enabled).Select(s => (s.Id, KeyChord.Parse(s.Keys))).ToList();
            var refused = await _host.SetHotkeysAsync(keys);
            if (!_recording) _refusedKeys = refused;
        }
        finally { _keysGate.Release(); }
    }

    public void Hotkey(string id)
    {
        if (_store.Find<Shortcut>(id) is { Enabled: true } s) _ = RunAsync(s.Action, "shortcut", s.Name);
    }

    // ---- running ---------------------------------------------------------------------------------

    public List<(DeskAction Action, string Name)> Quick() =>
        [.. _store.All<Profile>().Select(p => (new DeskAction { Kind = "profile", Value = p.Id }, p.Name)), .. _store.All<Layout>().Select(l => (new DeskAction { Kind = "layout", Value = l.Id }, l.Name))];

    /// <summary>Runs one action and writes it to the history. Never throws: nobody waits for a shortcut or a schedule.</summary>
    public async Task<Run?> RunAsync(DeskAction action, string trigger, string? label = null)
    {
        if (action.Kind == "show") { _host.ShowWindow(); return null; }
        if (action.Kind == "window")
        {
            try { MoveActive(action.Value); } catch (DeskException ex) { _host.Post("problem", ex.Info); }
            return null;
        }
        // The same action started twice, for example by holding a key down, runs once.
        var stop = new CancellationTokenSource();
        var key = $"{action.Kind}:{action.Value}";
        if (!_active.TryAdd(key, stop)) { stop.Dispose(); return null; }
        var (id, started, name) = (Ids.New(), _time.GetUtcNow(), label ?? "");
        List<Step> steps;
        try
        {
            Changed();
            switch (action.Kind)
            {
                case "profile":
                    var profile = _store.Find<Profile>(action.Value) ?? throw new DeskException("error.actionMissing");
                    name = profile.Name;
                    steps = await Task.Run(() => Launcher.RunAsync(profile, stop.Token));
                    if (_store.Find<Layout>(profile.Layout) is { } then)
                        steps.AddRange(await Task.Run(() => ArrangeAsync(then, TimeSpan.FromSeconds(20), stop.Token)));
                    break;
                case "layout":
                    var layout = _store.Find<Layout>(action.Value) ?? throw new DeskException("error.actionMissing");
                    name = layout.Name;
                    steps = await Task.Run(() => ArrangeAsync(layout, TimeSpan.Zero, stop.Token));
                    break;
                case "rule":
                    var rule = _store.Find<FileRule>(action.Value) ?? throw new DeskException("error.actionMissing");
                    name = rule.Name;
                    // Nobody looks at a preview here, so the user must have allowed exactly this version of the rule.
                    if (_store.Approval(rule.Id) != Rules.Version(rule)) throw new DeskException("error.ruleNotAllowed");
                    steps = await Task.Run(() => SortFiles(Rules.Preview(rule, _time.GetUtcNow().UtcDateTime, stop.Token), id, trigger, stop.Token));
                    break;
                case "remind":
                    _host.Notify(name, action.Value);
                    steps = [new("done", action.Value, Message.Of("did.reminded"))];
                    break;
                default: throw new DeskException("error.actionInvalid");
            }
        }
        catch (OperationCanceledException) { steps = [new("skipped", name, Message.Of("skip.stopped"))]; }
        catch (Exception ex) { steps = [new("failed", name, DeskException.Describe(ex))]; }
        finally { _active.TryRemove(key, out _); stop.Dispose(); }
        return Finish(id, action.Kind, name, trigger, started, steps);
    }

    private Run? Finish(string id, string kind, string name, string trigger, DateTimeOffset started, List<Step> steps)
    {
        if (_disposed) return null;
        var status = steps.Any(s => s.Status == "failed") ? steps.Any(s => s.Status == "done") ? "partial" : "failed" : "done";
        // A scheduled rule that found nothing to do is not worth a line every hour.
        if (steps.Count > 0 || trigger == "manual") _store.AddRun(id, kind, name, trigger, started, status, steps);
        Changed();
        if (status != "done" && trigger != "manual") _host.Post("failed", new { name });
        return new(id, kind, name, trigger, started, status, steps, false);
    }

    private void Missed(ScheduleItem s, DateTimeOffset at)
    {
        _store.AddRun(Ids.New(), s.Action.Kind, s.Name, "schedule", _time.GetUtcNow(), "missed", [new("skipped", s.Name, Message.Of("skip.missed", ("time", at.ToString("O"))))]);
        Changed();
    }

    private List<Step> SortFiles(Plan plan, string id, string trigger, CancellationToken stop)
    {
        _files.Wait(stop);
        try
        {
            if (plan.Items.Count == 0) return [];
            _store.AddRun(id, "rule", plan.RuleName, trigger, _time.GetUtcNow(), "running", []); // the journal refers to the run
            return Rules.Apply(plan, id, _store, n => _host.Post("progress", new { rule = plan.RuleId, done = n, total = plan.Items.Count }), stop);
        }
        finally { _files.Release(); }
    }

    private async Task<List<Step>> ArrangeAsync(Layout layout, TimeSpan wait, CancellationToken stop)
    {
        var before = new List<(nint, Rect, string)>();
        var steps = await Layouts.ApplyAsync(layout, Environment.ProcessId, wait, w => before.Add((w.Handle, w.Bounds, w.State)), stop);
        if (before.Count > 0) _before = before;
        return steps;
    }

    private static void MoveActive(string command)
    {
        var handle = DesktopWindows.Foreground();
        if (DesktopWindows.List().FirstOrDefault(w => w.Handle == handle) is not { } window) throw new DeskException("error.noActiveWindow");
        var target = Layouts.Command(command, window.Bounds, DesktopWindows.Screens());
        DesktopWindows.Place(handle, target ?? window.Bounds, target is null ? "maximized" : "normal");
    }

    public void StopAll() { foreach (var s in _active.Values) try { s.Cancel(); } catch (ObjectDisposedException) { } }

    // ---- calls from the page ---------------------------------------------------------------------

    public async Task<object?> CallAsync(string method, JsonElement args)
    {
        string S(string name) => args.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : throw new DeskException("error.dataInvalid");
        bool B(string name) => args.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
        switch (method)
        {
            case "state": return State();
            case "item.save":
                switch (S("kind"))
                {
                    case "profile": Save(Read<Profile>(args), Validation.Check); break;
                    case "rule": Save(Read<FileRule>(args), Validation.Check); break;
                    case "layout": Save(Read<Layout>(args), Validation.Check); break;
                    case "shortcut": await SaveShortcutAsync(Read<Shortcut>(args)); break;
                    case "schedule": Save(Read<ScheduleItem>(args), s => { Validation.Check(s); CheckTarget(s.Action); }); Reschedule(); break;
                    default: throw new DeskException("error.dataInvalid");
                }
                Changed();
                return null;
            case "item.delete": await DeleteAsync(S("kind"), S("id")); return null;
            case "run": return await RunAsync(new() { Kind = S("kind"), Value = S("value") }, "manual");
            case "stop": StopAll(); return null;

            case "rule.preview":
            {
                var rule = _store.Find<FileRule>(S("id")) ?? throw new DeskException("error.actionMissing");
                var plan = Rules.Preview(rule, _time.GetUtcNow().UtcDateTime);
                _plans.Clear(); // only the newest preview can be carried out
                _plans[plan.Id] = plan;
                return plan;
            }
            case "rule.apply":
            {
                if (!_plans.TryRemove(S("plan"), out var plan)) throw new DeskException("error.previewOld");
                if (_store.Find<FileRule>(plan.RuleId) is not { } rule || Rules.Version(rule) != plan.Version) throw new DeskException("error.previewOld");
                var stop = new CancellationTokenSource();
                if (!_active.TryAdd($"rule:{plan.RuleId}", stop)) { stop.Dispose(); throw new DeskException("error.busy"); }
                var (id, started) = (Ids.New(), _time.GetUtcNow());
                List<Step> steps;
                try { Changed(); steps = await Task.Run(() => SortFiles(plan, id, "manual", stop.Token)); }
                finally { _active.TryRemove($"rule:{plan.RuleId}", out _); stop.Dispose(); }
                return Finish(id, "rule", plan.RuleName, "manual", started, steps);
            }
            case "rule.allow":
            {
                var rule = _store.Find<FileRule>(S("id")) ?? throw new DeskException("error.actionMissing");
                // The version comes from the preview the user is looking at.
                if (B("on") && S("version") != Rules.Version(rule)) throw new DeskException("error.previewOld");
                _store.SetApproval(rule.Id, B("on") ? S("version") : null);
                Changed();
                return null;
            }

            case "windows.capture":
            {
                var screens = DesktopWindows.Screens();
                return new { screens, windows = DesktopWindows.List(Environment.ProcessId).Select(w => new { title = w.Title, place = Layouts.Describe(w, screens) }) };
            }
            case "windows.screens": return DesktopWindows.Screens();
            case "windows.restore":
            {
                var before = Interlocked.Exchange(ref _before, []);
                foreach (var (handle, bounds, state) in before) try { DesktopWindows.Place(handle, bounds, state); } catch (DeskException) { /* closed since then */ }
                return before.Count;
            }

            case "keys.recording": _recording = B("on"); await RegisterAsync(); return null;
            case "keys.check":
            {
                var keys = KeyChord.Parse(S("keys"));
                var character = (keys.Modifiers & (KeyChord.Ctrl | KeyChord.Alt | KeyChord.Win)) == (KeyChord.Ctrl | KeyChord.Alt) ? DesktopWindows.AltGrCharacter(keys.Key, (keys.Modifiers & KeyChord.Shift) != 0) : null;
                return new { keys = keys.ToString(), character };
            }

            case "runs": return _store.Runs();
            case "runs.clear": _store.ClearRuns(); Changed(); return null;
            case "run.undo":
            {
                var run = _store.FindRun(S("id")) ?? throw new DeskException("error.actionMissing");
                await _files.WaitAsync();
                List<Step> steps;
                var started = _time.GetUtcNow();
                try { steps = await Task.Run(() => Rules.Undo(run.Id, _store)); } finally { _files.Release(); }
                return Finish(Ids.New(), "undo", run.Name, "manual", started, steps);
            }

            case "startMenu": return await Task.Run(() => Launcher.StartMenu());
            case "pick": return await _host.PickAsync(S("kind"), "");
            case "settings.set":
                if (!Allowed.TryGetValue(S("key"), out var values) || !values.Contains(S("value"))) throw new DeskException("error.dataInvalid");
                _store.SetSetting(S("key"), S("value"));
                _host.SettingsChanged();
                return null;
            case "autostart.set": _autostart.Set(B("on")); Changed(); return null;
            case "pause": await SetPausedAsync(B("on")); return null;
            case "data.open":
                using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_host.DataFolder) { UseShellExecute = true })) return null;

            case "export":
            {
                if (await _host.PickAsync("save", $"DeskOps-{_time.GetLocalNow():yyyy-MM-dd}.deskops.json") is not { } file) return false;
                await File.WriteAllTextAsync(file, Json.Write(Transfer.Export(_store)));
                return true;
            }
            case "import.read":
            {
                if (await _host.PickAsync("import", "") is not { } file) return null;
                if (new FileInfo(file).Length > Transfer.MaxBytes) throw new DeskException("error.importInvalid");
                _import = Transfer.Read(await File.ReadAllTextAsync(file));
                return _import.Items.Select(i => new { kind = i is ScheduleItem ? "schedule" : i is FileRule ? "rule" : i.GetType().Name.ToLowerInvariant(), name = i.Name, details = Details(i) });
            }
            case "import.confirm":
            {
                var bundle = Interlocked.Exchange(ref _import, null) ?? throw new DeskException("error.importInvalid");
                var count = Transfer.Import(bundle, _store);
                Changed();
                return count;
            }
            case "examples":
            {
                var count = Transfer.Import(Transfer.Read(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "samples", $"examples.{(S("language") == "tr" ? "tr" : "en")}.deskops.json"))), _store);
                Changed();
                return count;
            }
            default: throw new DeskException("error.dataInvalid");
        }
    }

    /// <summary>What an imported item would do, word for word, so that the user can judge a file from someone else.</summary>
    private static string[] Details(IItem item) => item switch
    {
        Profile p => [.. p.Items.Select(i => $"{i.Target} {i.Arguments}".Trim() + (i.WorkingFolder.Length > 0 ? $"  [{i.WorkingFolder}]" : ""))],
        FileRule r => [r.Folder, .. r.Lines.Select(l => $"{l.Pattern}: {l.Action} {l.Destination} {l.NewName}".Trim())],
        Shortcut s => [s.Keys],
        _ => [],
    };

    private object State() => new
    {
        version = _host.Version, dataFolder = _host.DataFolder,
        settings = Allowed.Keys.ToDictionary(k => k, Setting),
        paused = Paused, autostart = _autostart.Enabled, canRestore = _before.Count > 0,
        profiles = _store.All<Profile>(), layouts = _store.All<Layout>(), shortcuts = _store.All<Shortcut>(),
        rules = _store.All<FileRule>().Select(r => new { item = r, version = Rules.Version(r), allowed = _store.Approval(r.Id) == Rules.Version(r) }),
        schedules = _store.All<ScheduleItem>().Select(s => new { item = s, next = _scheduler.NextOf(s.Id) }),
        refusedKeys = _refusedKeys, active = _active.Keys, recent = _store.Runs(8),
    };

    private static T Read<T>(JsonElement args)
    {
        try { return args.GetProperty("item").Deserialize<T>(Json.Options) ?? throw new DeskException("error.dataInvalid"); }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException) { throw new DeskException("error.dataInvalid"); }
    }

    private void Save<T>(T item, Action<T> check) where T : IItem
    {
        try { check(item); } catch (NullReferenceException) { throw new DeskException("error.dataInvalid"); }
        _store.Save(item);
    }

    private void CheckTarget(DeskAction a)
    {
        var ok = a.Kind switch { "profile" => _store.Find<Profile>(a.Value) is not null, "rule" => _store.Find<FileRule>(a.Value) is not null, "layout" => _store.Find<Layout>(a.Value) is not null, _ => true };
        if (!ok) throw new DeskException("error.actionEmpty");
    }

    private async Task SaveShortcutAsync(Shortcut s)
    {
        Save(s, x =>
        {
            Validation.Check(x);
            CheckTarget(x.Action);
            if (x.Enabled && _store.All<Shortcut>().FirstOrDefault(o => o.Id != x.Id && o.Enabled && o.Keys == x.Keys) is { } other) throw new DeskException("error.keysUsed", ("name", other.Name));
        });
        await RegisterAsync();
    }

    private void Reschedule() => _scheduler.Load(_store.All<ScheduleItem>(), _time.GetUtcNow());

    private async Task DeleteAsync(string kind, string id)
    {
        switch (kind)
        {
            case "profile": _store.Delete<Profile>(id); break;
            case "rule": _store.Delete<FileRule>(id); break;
            case "layout":
                _store.Delete<Layout>(id);
                foreach (var p in _store.All<Profile>().Where(p => p.Layout == id)) { p.Layout = ""; _store.Save(p); }
                break;
            case "shortcut": _store.Delete<Shortcut>(id); break;
            case "schedule": _store.Delete<ScheduleItem>(id); break;
            default: throw new DeskException("error.dataInvalid");
        }
        // Whatever started the deleted item is switched off instead of failing again and again.
        foreach (var s in _store.All<Shortcut>().Where(s => s.Action.Kind == kind && s.Action.Value == id)) { s.Enabled = false; s.Action.Value = ""; _store.Save(s); }
        foreach (var s in _store.All<ScheduleItem>().Where(s => s.Action.Kind == kind && s.Action.Value == id)) { s.Enabled = false; s.Action.Value = ""; _store.Save(s); }
        Reschedule();
        await RegisterAsync();
        Changed();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopAll();
        _timer.Dispose();
        // Lets a file operation that is under way finish and reach the journal.
        _files.Wait(TimeSpan.FromSeconds(5));
    }
}
