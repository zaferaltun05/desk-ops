using DeskOps.Core;

namespace DeskOps.Tests;

public sealed class RuleTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 3, 10, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Old = new(2025, 11, 5, 12, 0, 0, DateTimeKind.Utc);
    private readonly TempFolder _work = new();
    private readonly TempFolder _data = new();
    private readonly Store _store;
    public RuleTests() => _store = new Store(_data["desk.db"]);
    public void Dispose() { _store.Dispose(); _work.Dispose(); _data.Dispose(); }

    private FileRule Rule(params RuleLine[] lines) => new() { Name = "Test", Folder = _work.Path, Lines = [.. lines] };
    private Plan Preview(FileRule rule) => Rules.Preview(rule, Now);
    private List<Step> Apply(Plan plan, string run = "run1", CancellationToken stop = default)
    {
        _store.AddRun(run, "rule", "Test", "manual", DateTimeOffset.UtcNow, "running", []);
        return Rules.Apply(plan, run, _store, null, stop);
    }

    [Fact]
    public void Preview_changes_nothing_and_apply_does_what_it_showed()
    {
        _work.File("a.jpg", "1", Old); _work.File("b.pdf", "2", Old); _work.File("c.xyz", "3", Old);
        var before = _work.Tree();
        var plan = Preview(Rule(new RuleLine { Pattern = "*.jpg; *.png", Destination = @"Pictures\{year}-{month}" }, new RuleLine { Pattern = "*.pdf", Destination = "Papers", Action = "copy" }));
        Assert.Equal(before, _work.Tree());
        Assert.False(Directory.Exists(_work["Pictures"]));
        Assert.Equal(1, plan.Unmatched);
        Assert.All(Apply(plan), s => Assert.Equal("done", s.Status));
        Assert.Equal(["Papers\\b.pdf", "Pictures\\2025-11\\a.jpg", "b.pdf", "c.xyz"], _work.Tree());
        Assert.All(plan.Items, i => Assert.True(File.Exists(i.To)));
    }

    [Fact]
    public void First_matching_line_wins()
    {
        _work.File("invoice march.pdf"); _work.File("other.pdf");
        var plan = Preview(Rule(new RuleLine { Pattern = "*.pdf", Contains = "INVOICE", Destination = "Invoices" }, new RuleLine { Pattern = "*.pdf", Destination = "Papers" }));
        Assert.Equal([0, 1], plan.Items.Select(i => i.Line));
    }

    [Fact]
    public void Age_and_size_limits()
    {
        _work.File("old.log", "x", Now.AddDays(-31)); _work.File("new.log", "x", Now.AddDays(-29)); _work.File("big.log", new string('x', 1024 * 1024), Now);
        Assert.Equal("old.log", Path.GetFileName(Assert.Single(Preview(Rule(new RuleLine { OlderThanDays = 30, Destination = "Old" })).Items).From));
        Assert.Equal("big.log", Path.GetFileName(Assert.Single(Preview(Rule(new RuleLine { LargerThanMb = 1, Destination = "Big" })).Items).From));
    }

    [Fact]
    public void Existing_files_are_never_replaced()
    {
        _work.File("a.txt", "new"); _work.File("To\\a.txt", "old");
        Assert.Equal("skip.exists", Assert.Single(Preview(Rule(new RuleLine { Destination = "To", IfExists = "skip" })).Items).Skip);
        Apply(Preview(Rule(new RuleLine { Destination = "To" })));
        Assert.Equal("old", File.ReadAllText(_work["To\\a.txt"]));
        Assert.Equal("new", File.ReadAllText(_work["To\\a (2).txt"]));
    }

    [Fact]
    public void Two_files_with_the_same_target_name_both_survive()
    {
        _work.File("one\\a.txt", "1"); _work.File("two\\a.txt", "2");
        var rule = Rule(new RuleLine { Destination = "All" }); rule.Subfolders = true;
        Apply(Preview(rule));
        Assert.Equal(["All\\a (2).txt", "All\\a.txt"], _work.Tree());
        Assert.Empty(Preview(rule).Items); // everything is in place: the next run has nothing to do
    }

    [Fact]
    public void A_target_that_appears_after_the_preview_is_kept()
    {
        _work.File("a.txt", "mine");
        var plan = Preview(Rule(new RuleLine { Destination = "To" }));
        _work.File("To\\a.txt", "theirs");
        Assert.Equal("skip.exists", Assert.Single(Apply(plan)).Detail!.Key);
        Assert.Equal("theirs", File.ReadAllText(_work["To\\a.txt"]));
        Assert.Equal("mine", File.ReadAllText(_work["a.txt"]));
    }

    [Fact]
    public void A_file_that_changed_after_the_preview_stays()
    {
        _work.File("a.txt", "1"); _work.File("b.txt", "1");
        var plan = Preview(Rule(new RuleLine { Destination = "To" }));
        _work.File("a.txt", "12"); File.Delete(_work["b.txt"]);
        Assert.All(Apply(plan), s => Assert.Equal("skip.changed", s.Detail!.Key));
        Assert.Equal(["a.txt"], _work.Tree());
    }

    [Fact]
    public void A_locked_file_fails_alone()
    {
        _work.File("a.txt"); _work.File("b.txt");
        var plan = Preview(Rule(new RuleLine { Destination = "To" }));
        using (File.Open(_work["a.txt"], FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Equal(["failed", "done"], Apply(plan).Select(s => s.Status));
        Assert.Equal(["To\\b.txt", "a.txt"], _work.Tree());
    }

    [Fact]
    public void Downloads_in_progress_and_hidden_files_are_left_alone()
    {
        _work.File("film.mp4.crdownload"); File.SetAttributes(_work.File("desktop.ini"), FileAttributes.Hidden);
        Assert.Equal("skip.unfinished", Assert.Single(Preview(Rule(new RuleLine { Destination = "To" })).Items).Skip);
    }

    [Fact]
    public void Renaming_with_a_date_happens_once()
    {
        _work.File("scan.pdf", "x", Old);
        var rule = Rule(new RuleLine { Action = "rename", NewName = "{date} {name}" });
        Apply(Preview(rule));
        Assert.Equal(["2025-11-05 scan.pdf"], _work.Tree());
        Assert.Empty(Preview(rule).Items);
    }

    [Fact]
    public void Renaming_without_the_old_name_numbers_files_and_happens_once()
    {
        _work.File("a.jpg", "1", Old); _work.File("b.jpg", "2", Old);
        var rule = Rule(new RuleLine { Action = "rename", NewName = "Photo {date}" });
        Apply(Preview(rule));
        Assert.Equal(["Photo 2025-11-05 (2).jpg", "Photo 2025-11-05.jpg"], _work.Tree());
        Assert.Empty(Preview(rule).Items);
    }

    [Fact]
    public void Copying_again_makes_no_second_copy()
    {
        _work.File("a.txt");
        var rule = Rule(new RuleLine { Action = "copy", Destination = "Backup" });
        Apply(Preview(rule));
        Assert.Empty(Preview(rule).Items);
        Rules.Undo("run1", _store);
        Assert.Equal(["a.txt"], _work.Tree());
    }

    [Fact]
    public void Undo_restores_files_and_removes_the_folders_it_made()
    {
        _work.File("a.jpg", "1", Old); _work.File("b.jpg", "2", Old);
        var before = _work.Tree();
        Apply(Preview(Rule(new RuleLine { Destination = "Pictures/{year}/{month}" })));
        Assert.All(Rules.Undo("run1", _store), s => Assert.Equal("done", s.Status));
        Assert.Equal(before, _work.Tree());
        Assert.False(Directory.Exists(_work["Pictures"]));
        Assert.Empty(Rules.Undo("run1", _store));
    }

    [Fact]
    public void Undo_leaves_changed_files_and_never_replaces()
    {
        _work.File("a.txt", "1"); _work.File("b.txt", "1");
        Apply(Preview(Rule(new RuleLine { Destination = "To" })));
        File.WriteAllText(_work["To\\a.txt"], "edited"); _work.File("b.txt", "another");
        Assert.All(Rules.Undo("run1", _store), s => Assert.Equal("skipped", s.Status));
        Assert.Equal(["To\\a.txt", "To\\b.txt", "b.txt"], _work.Tree());
        Assert.Equal("another", File.ReadAllText(_work["b.txt"]));
    }

    [Fact]
    public void Recycle_goes_to_the_bin_and_is_not_undone_here()
    {
        _work.File("trash me.tmp2");
        Assert.Equal("did.recycle", Assert.Single(Apply(Preview(Rule(new RuleLine { Pattern = "*.tmp2", Action = "recycle" })))).Detail!.Key);
        Assert.Empty(_work.Tree());
        Assert.Equal("undo.recycle", Assert.Single(Rules.Undo("run1", _store)).Detail!.Key);
        Assert.False(_store.FindRun("run1")!.CanUndo);
    }

    [Fact]
    public void Stopping_leaves_the_rest_untouched()
    {
        _work.File("a.txt");
        Assert.Equal("skip.stopped", Assert.Single(Apply(Preview(Rule(new RuleLine { Destination = "To" })), stop: new CancellationToken(true))).Detail!.Key);
        Assert.Equal(["a.txt"], _work.Tree());
    }

    [Fact]
    public void After_a_crash_the_disk_decides()
    {
        _store.AddRun("run1", "rule", "Test", "manual", DateTimeOffset.UtcNow, "running", []);
        var moved = new FileInfo(_work.File("To\\a.txt", "1", Old)); _work.File("b.txt", "1", Old);
        _store.Begin("run1", "move", _work["a.txt"], _work["To\\a.txt"], moved.Length, moved.LastWriteTimeUtc, 1);
        _store.Begin("run1", "move", _work["b.txt"], _work["To\\b.txt"], 1, Old, 0);
        Rules.Settle(_store);
        Assert.Equal(["done", "failed"], _store.Journal("run1").Select(j => j.State));
        Rules.Undo("run1", _store);
        Assert.Equal(["a.txt", "b.txt"], _work.Tree());
    }

    [Fact]
    public void Junctions_are_not_followed()
    {
        using var other = new TempFolder(); other.File("outside.txt");
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", _work["link"], other.Path]) { CreateNoWindow = true, RedirectStandardOutput = true })!) p.WaitForExit();
        Assert.True(Directory.Exists(_work["link"]));
        var rule = Rule(new RuleLine { Destination = "To" }); rule.Subfolders = true;
        Assert.Empty(Preview(rule).Items);
        Directory.Delete(_work["link"]);
    }

    [Theory]
    [InlineData(@"C:\")] [InlineData(@"%SystemRoot%\System32")] [InlineData(@"%ProgramFiles%\Any")] [InlineData("%USERPROFILE%")] [InlineData(@"%APPDATA%\Any")] [InlineData(@"C:\Users")]
    public void System_places_are_refused_as_source_and_target(string path)
    {
        var rule = Rule(new RuleLine { Destination = "x" }); rule.Folder = path;
        Assert.Equal("error.pathProtected", Assert.Throws<DeskException>(() => Preview(rule)).Info.Key);
        _work.File("a.txt");
        Assert.Equal("error.pathProtected", Assert.Throws<DeskException>(() => Preview(Rule(new RuleLine { Destination = path }))).Info.Key);
    }

    [Theory]
    [InlineData(@"\\?\C:\Windows\Temp")] [InlineData(@"\\.\C:\Windows")] [InlineData(@"\\localhost\C$\Windows")] [InlineData("//localhost/c$/Users")] [InlineData(@"\\LOCALHOST\Shared")] [InlineData(@"\\127.0.0.1\Shared")] [InlineData(@"\\--1.ipv6-literal.net\Shared")] [InlineData(@"\\2130706433\Shared")]
    public void Other_spellings_of_system_places_are_refused(string path)
    {
        var rule = Rule(new RuleLine { Destination = "x" }); rule.Folder = path;
        Assert.Equal("error.pathProtected", Assert.Throws<DeskException>(() => Preview(rule)).Info.Key);
        _work.File("a.txt");
        Assert.Equal("error.pathProtected", Assert.Throws<DeskException>(() => Preview(Rule(new RuleLine { Destination = path }))).Info.Key);
    }

    [Fact]
    public void Every_address_of_this_computer_is_refused_as_a_share()
    {
        foreach (var a in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address))
        {
            var host = a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? a.ToString().Replace(':', '-').Replace('%', 's') + ".ipv6-literal.net" : a.ToString();
            Assert.Throws<DeskException>(() => Files.RefuseProtectedName($@"\\{host}\Shared\x"));
        }
        Assert.Throws<DeskException>(() => Files.RefuseProtectedName(@"\\--ffff-127.0.0.1.ipv6-literal.net\Shared"));
        Files.RefuseProtectedName(@"\\server\Shared\x");
    }

    [Fact]
    public void A_junction_into_a_system_place_is_refused()
    {
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", _work["link"], Environment.SystemDirectory]) { CreateNoWindow = true, RedirectStandardOutput = true })!) p.WaitForExit();
        _work.File("a.txt");
        Assert.Equal("error.pathProtected", Assert.Throws<DeskException>(() => Preview(Rule(new RuleLine { Destination = @"link\new" }))).Info.Key);
        Directory.Delete(_work["link"]);
    }

    [Fact]
    public void A_target_that_becomes_a_link_after_the_preview_is_refused()
    {
        _work.File("a.txt");
        var plan = Preview(Rule(new RuleLine { Destination = "To" }));
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", _work["To"], Environment.SystemDirectory]) { CreateNoWindow = true, RedirectStandardOutput = true })!) p.WaitForExit();
        Assert.Equal("error.pathProtected", Assert.Single(Apply(plan)).Detail!.Key);
        Directory.Delete(_work["To"]);
        Assert.Equal(["a.txt"], _work.Tree());
    }

    [Fact]
    public void Undo_does_not_follow_a_folder_that_became_a_link()
    {
        _work.File("in\\a.txt");
        var rule = Rule(new RuleLine { Destination = _work["To"] }); rule.Folder = _work["in"];
        Apply(Preview(rule));
        Directory.Delete(_work["in"]);
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", _work["in"], Environment.SystemDirectory]) { CreateNoWindow = true, RedirectStandardOutput = true })!) p.WaitForExit();
        Assert.Equal("error.pathProtected", Assert.Single(Rules.Undo("run1", _store)).Detail!.Key);
        Directory.Delete(_work["in"]);
        Assert.Equal(["To\\a.txt"], _work.Tree());
    }

    [Fact]
    public void Checking_an_imported_network_path_does_not_contact_the_server()
    {
        var rule = Rule(new RuleLine { Destination = "x" }); rule.Folder = @"\\192.0.2.1\share\in"; // reserved address: a connection attempt takes many seconds
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Validation.Check(rule);
        Assert.True(watch.ElapsedMilliseconds < 500);
    }

    [Fact]
    public void A_file_name_of_dots_does_not_lead_out_of_the_folder()
    {
        File.WriteAllText(@"\\?\" + _work["...txt"], "x");
        Assert.Equal("skip.nameInvalid", Assert.Single(Preview(Rule(new RuleLine { Destination = @"{name}\in" })).Items).Skip);
    }

    [Theory]
    [InlineData(@"..\out")] [InlineData(@"a\..\..\b")] [InlineData("C:out")] [InlineData(@"\out")] [InlineData("a|b")] [InlineData("{nope}")] [InlineData("")]
    public void Bad_destinations_are_refused(string destination) =>
        Assert.Throws<DeskException>(() => Validation.Check(Rule(new RuleLine { Destination = destination })));

    [Fact]
    public void Five_thousand_files_are_previewed_and_moved_quickly()
    {
        for (var i = 0; i < 5000; i++) File.WriteAllText(_work[$"f{i}.txt"], "x");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var plan = Preview(Rule(new RuleLine { Destination = "To" }));
        var preview = watch.Elapsed;
        Assert.Equal(5000, Apply(plan).Count(s => s.Status == "done"));
        Assert.True(preview < TimeSpan.FromSeconds(3) && watch.Elapsed < TimeSpan.FromSeconds(40), $"{preview} {watch.Elapsed}");
    }
}
