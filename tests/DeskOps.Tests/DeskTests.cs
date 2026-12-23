using System.Text.Json;
using DeskOps.Core;

namespace DeskOps.Tests;

public sealed class DeskTests : IDisposable
{
    private readonly Rig _rig = new();
    private readonly TempFolder _files = new();
    public void Dispose() { _rig.Dispose(); _files.Dispose(); }

    private FileRule Rule() => new() { Id = "rule1", Name = "Sort", Folder = _files.Path, Lines = [new() { Pattern = "*.txt", Destination = "Text" }] };
    private static ScheduleItem Remind(string kind = "daily", string time = "09:00") => new() { Id = "s1", Name = "Tea", Kind = kind, Time = time, Action = new() { Kind = "remind", Value = "Drink tea" } };

    [Fact]
    public async Task Preview_apply_history_undo()
    {
        _files.File("a.txt");
        await _rig.Save("rule", Rule());
        var plan = await _rig.Call("rule.preview", new { id = "rule1" });
        Assert.Equal(["a.txt"], _files.Tree());
        var run = await _rig.Call("rule.apply", new { plan = plan.GetProperty("id").GetString() });
        Assert.Equal("done", run.GetProperty("status").GetString());
        Assert.Equal(["Text\\a.txt"], _files.Tree());
        var entry = (await _rig.Call("runs"))[0];
        Assert.True(entry.GetProperty("canUndo").GetBoolean());
        await _rig.Call("run.undo", new { id = entry.GetProperty("id").GetString() });
        Assert.Equal(["a.txt"], _files.Tree());
        Assert.Equal(["undo", "rule"], (await _rig.Call("runs")).EnumerateArray().OrderByDescending(r => r.GetProperty("kind").GetString()).Select(r => r.GetProperty("kind").GetString()!));
        Assert.DoesNotContain((await _rig.Call("runs")).EnumerateArray(), r => r.GetProperty("canUndo").GetBoolean());
    }

    [Fact]
    public async Task A_preview_counts_once_and_only_for_the_version_it_showed()
    {
        _files.File("a.txt");
        await _rig.Save("rule", Rule());
        var id = (await _rig.Call("rule.preview", new { id = "rule1" })).GetProperty("id").GetString();
        var changed = Rule(); changed.Lines[0].Destination = "Other";
        await _rig.Save("rule", changed);
        Assert.Equal("error.previewOld", await _rig.Fails("rule.apply", new { plan = id }));
        Assert.Equal("error.previewOld", await _rig.Fails("rule.apply", new { plan = "guess" }));
        Assert.Equal(["a.txt"], _files.Tree());
    }

    [Fact]
    public async Task Unattended_runs_need_permission_for_exactly_this_rule()
    {
        _files.File("a.txt");
        await _rig.Save("rule", Rule());
        var run = await _rig.Desk.RunAsync(new() { Kind = "rule", Value = "rule1" }, "schedule");
        Assert.Equal("error.ruleNotAllowed", run!.Steps.Single().Detail!.Key);
        Assert.Equal(["a.txt"], _files.Tree());

        var version = (await _rig.Call("rule.preview", new { id = "rule1" })).GetProperty("version").GetString();
        await _rig.Call("rule.allow", new { id = "rule1", on = true, version });
        Assert.Equal("done", (await _rig.Desk.RunAsync(new() { Kind = "rule", Value = "rule1" }, "schedule"))!.Status);
        Assert.Equal(["Text\\a.txt"], _files.Tree());

        var changed = Rule(); changed.Lines[0].Action = "recycle";
        await _rig.Save("rule", changed);
        Assert.Equal("failed", (await _rig.Desk.RunAsync(new() { Kind = "rule", Value = "rule1" }, "schedule"))!.Status);
    }

    [Fact]
    public async Task Schedules_fire_once_and_plan_the_next_day()
    {
        await _rig.Desk.StartAsync();
        await _rig.Save("schedule", Remind());
        _rig.Tick();
        Assert.Empty(_rig.Host.Notes);
        _rig.Time.Now = _rig.Time.Now.AddHours(1);
        _rig.Tick(); _rig.Tick();
        Assert.Equal(("Tea", "Drink tea"), Assert.Single(_rig.Host.Notes));
        Assert.Equal("2026-03-11T09:00:00+00:00", (await _rig.Call("state")).GetProperty("schedules")[0].GetProperty("next").GetString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_time_that_passed_while_closed_runs_late_or_is_recorded(bool catchUp)
    {
        await _rig.Desk.StartAsync();
        var s = Remind(); s.CatchUp = catchUp;
        await _rig.Save("schedule", s);
        _rig.Restart();
        _rig.Time.Now = _rig.Time.Now.AddDays(3);
        await _rig.Desk.StartAsync();
        _rig.Tick(); _rig.Tick();
        Assert.Equal(catchUp ? 1 : 0, _rig.Host.Notes.Count);
        Assert.Equal(catchUp ? "done" : "missed", Assert.Single(_rig.Store.Runs()).Status);
    }

    [Fact]
    public async Task Pause_stops_keys_and_schedules()
    {
        await _rig.Desk.StartAsync();
        await _rig.Save("schedule", Remind());
        await _rig.Save("shortcut", new Shortcut { Name = "Half", Keys = "Ctrl+Alt+F9", Action = new() { Kind = "window", Value = "leftHalf" } });
        Assert.Single(_rig.Host.Keys);
        await _rig.Call("pause", new { on = true });
        Assert.Empty(_rig.Host.Keys);
        _rig.Time.Now = _rig.Time.Now.AddHours(1);
        _rig.Tick();
        Assert.Empty(_rig.Host.Notes);
        await _rig.Call("pause", new { on = false });
        _rig.Tick();
        Assert.Single(_rig.Host.Notes);
        Assert.Single(_rig.Host.Keys);
    }

    [Fact]
    public async Task Start_schedules_run_when_the_program_starts()
    {
        await _rig.Save("schedule", Remind("start"));
        _rig.Restart();
        await _rig.Desk.StartAsync();
        Assert.Single(_rig.Host.Notes);
    }

    [Fact]
    public async Task Double_and_refused_keys_are_reported()
    {
        Shortcut S(string name) => new() { Name = name, Keys = "alt+ctrl+F9", Action = new() { Kind = "show" } };
        await _rig.Save("shortcut", S("First"));
        Assert.Equal("error.keysUsed", (await Assert.ThrowsAsync<DeskException>(() => _rig.Save("shortcut", S("Second")))).Info.Key);
        _rig.Host.Refuse.Add("Ctrl+Alt+F9");
        await _rig.Call("pause", new { on = false });
        Assert.Equal(1, (await _rig.Call("state")).GetProperty("refusedKeys").GetArrayLength());
        await _rig.Call("keys.recording", new { on = true });
        Assert.Empty(_rig.Host.Keys);
        await _rig.Call("keys.recording", new { on = false });
        Assert.Single(_rig.Host.Keys);
    }

    [Fact]
    public async Task Deleting_switches_off_what_depended_on_it()
    {
        await _rig.Save("profile", new Profile { Id = "p1", Name = "Work", Items = [new() { Target = "notepad.exe" }] });
        await _rig.Save("shortcut", new Shortcut { Name = "Go", Keys = "Ctrl+Alt+F9", Action = new() { Kind = "profile", Value = "p1" } });
        await _rig.Call("item.delete", new { kind = "profile", id = "p1" });
        Assert.False(_rig.Store.All<Shortcut>().Single().Enabled);
        Assert.Empty(_rig.Host.Keys);
    }

    [Fact]
    public async Task Export_and_import_keep_links_but_nothing_starts_by_itself()
    {
        await _rig.Save("rule", Rule());
        var s = Remind(); s.Action = new() { Kind = "rule", Value = "rule1" };
        await _rig.Save("schedule", s);
        _rig.Host.Picked = _files["backup.json"];
        await _rig.Call("export");
        Assert.Equal(2, (await _rig.Call("import.read")).GetArrayLength());
        Assert.Single(_rig.Store.All<FileRule>()); // reading alone adds nothing
        await _rig.Call("import.confirm");
        Assert.Equal(2, _rig.Store.All<FileRule>().Count);
        var added = _rig.Store.All<ScheduleItem>().Single(x => x.Id != "s1");
        Assert.False(added.Enabled);
        Assert.NotNull(_rig.Store.Find<FileRule>(added.Action.Value));
        Assert.NotEqual("rule1", added.Action.Value);
        Assert.Null(_rig.Store.Approval(added.Action.Value));
    }

    [Theory]
    [InlineData("nonsense")] [InlineData("{}")] [InlineData("null")] [InlineData("""{"format":"other"}""")]
    [InlineData("""{"format":"deskops","profiles":null}""")] [InlineData("""{"format":"deskops","profiles":[null]}""")] [InlineData("""{"format":"deskops","version":9}""")]
    [InlineData("""{"format":"deskops","profiles":[{"id":"a","name":"x","items":[{"kind":"url","target":"file:///c:/x"}]}]}""")]
    [InlineData("""{"format":"deskops","rules":[{"id":"a","name":"x","folder":"C:\\Windows","lines":[{"destination":"x"}]}]}""")]
    public void Bad_import_files_are_refused(string json)
    {
        if (json == "{}") Assert.Empty(Transfer.Read(json).Items); // an empty but valid file
        else Assert.Throws<DeskException>(() => Transfer.Read(json));
    }

    [Fact]
    public async Task Bad_input_from_the_page_is_refused()
    {
        Assert.Equal("error.dataInvalid", await _rig.Fails("nope"));
        Assert.Equal("error.dataInvalid", await _rig.Fails("item.save", new { kind = "rule" }));
        Assert.Equal("error.dataInvalid", await _rig.Fails("item.save", new { kind = "rule", item = new { id = "x", name = "x", folder = _files.Path, lines = (object?)null } }));
        Assert.Equal("error.dataInvalid", await _rig.Fails("settings.set", new { key = "paused", value = "x" }));
        Assert.Equal("error.nameMissing", await _rig.Fails("item.save", new { kind = "rule", item = new { id = "x", name = " " } }));
        Assert.Equal("error.actionEmpty", await _rig.Fails("item.save", new { kind = "schedule", item = new { id = "x", name = "x", action = new { kind = "rule", value = "missing" } } }));
    }

    [Fact]
    public async Task An_interrupted_run_is_shown_as_failed_after_restart()
    {
        _rig.Store.AddRun("r1", "rule", "Sort", "manual", DateTimeOffset.UtcNow, "running", []);
        _rig.Restart();
        Assert.Equal("failed", _rig.Store.FindRun("r1")!.Status);
        await _rig.Call("runs.clear");
        Assert.Empty(_rig.Store.Runs());
    }

    [Fact]
    public void A_file_from_a_newer_version_is_not_touched()
    {
        var file = _files["new.db"];
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={file};Pooling=False")) { db.Open(); using var c = db.CreateCommand(); c.CommandText = "PRAGMA user_version=2"; c.ExecuteNonQuery(); }
        Assert.Throws<InvalidDataException>(() => new Store(file));
        File.Delete(file); // not locked
    }
}
