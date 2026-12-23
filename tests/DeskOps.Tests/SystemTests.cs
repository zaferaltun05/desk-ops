using System.Windows.Forms;
using DeskOps.Core;

namespace DeskOps.Tests;

/// <summary>Real windows, real processes and real link files.</summary>
public sealed class SystemTests : IDisposable
{
    private readonly TempFolder _work = new();
    public void Dispose() => _work.Dispose();

    /// <summary>Opens small windows on their own thread with a message loop, as another program would.</summary>
    private static async Task WithWindows(string[] titles, Func<Task> test)
    {
        var ready = new TaskCompletionSource();
        ApplicationContext? context = null;
        var forms = new List<Form>();
        var thread = new Thread(() =>
        {
            foreach (var t in titles) { var f = new Form { Text = t, StartPosition = FormStartPosition.Manual, Left = 40, Top = 40, Width = 400, Height = 300 }; f.Show(); forms.Add(f); }
            context = new();
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            forms[0].BeginInvoke(ready.SetResult);
            Application.Run(context);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await ready.Task;
        try { await test(); }
        finally { forms[0].Invoke(() => { forms.ForEach(f => f.Close()); context!.ExitThread(); }); thread.Join(5000); }
    }

    [Fact]
    public Task A_layout_moves_real_windows_and_reports_missing_ones() => WithWindows(["DeskOps test one", "DeskOps test two"], async () =>
    {
        var screens = DesktopWindows.Screens();
        Assert.True(screens[0].Primary);
        var app = DesktopWindows.List().First(w => w.Title == "DeskOps test one").App;
        var layout = new Layout
        {
            Name = "Test", Screens = screens,
            Windows = [new() { App = app, TitleContains = "test one", X = 0, W = .5, H = .5 }, new() { App = app, TitleContains = "test two", X = .5, Y = .5, W = .5, H = .5 }, new() { App = "not-there.exe" }],
        };
        var steps = await Layouts.ApplyAsync(layout, 0, TimeSpan.Zero, null, default);
        Assert.Equal(["did.placed", "did.placed", "skip.notOpen"], steps.Select(s => s.Detail!.Key));
        var open = DesktopWindows.List();
        for (var i = 0; i < 2; i++)
        {
            var got = open.First(w => w.Title == $"DeskOps test {(i == 0 ? "one" : "two")}").Bounds; var want = Layouts.Target(layout.Windows[i], screens);
            Assert.True(Math.Abs(got.X - want.X) <= 2 && Math.Abs(got.Y - want.Y) <= 2 && Math.Abs(got.W - want.W) <= 2 && Math.Abs(got.H - want.H) <= 2, $"{got} instead of {want}");
        }
        // Reading the positions and applying them again must not make windows creep.
        var again = Layouts.Describe(open.First(w => w.Title == "DeskOps test two"), screens);
        Assert.Equal((.5, .5), (Math.Round(again.X, 2), Math.Round(again.Y, 2)));
    });

    [Fact]
    public Task Maximized_and_minimized_windows_can_be_placed() => WithWindows(["DeskOps test state"], async () =>
    {
        await Task.Yield();
        var handle = DesktopWindows.List().First(w => w.Title == "DeskOps test state").Handle;
        var target = new Rect(60, 60, 500, 400);
        foreach (var state in new[] { "maximized", "minimized", "maximized", "normal" })
        {
            var got = DesktopWindows.Place(handle, target, state);
            Assert.Equal(state, DesktopWindows.State(handle));
            if (state == "normal") Assert.True(Math.Abs(got.X - 60) <= 2 && Math.Abs(got.W - 500) <= 2, $"{got}");
        }
    });

    [Fact]
    public Task A_layout_waits_for_a_window_that_opens_late() => WithWindows(["DeskOps early"], async () =>
    {
        var app = DesktopWindows.List().First(w => w.Title == "DeskOps early").App;
        var layout = new Layout { Name = "Test", Screens = DesktopWindows.Screens(), Windows = [new() { App = app, TitleContains = "DeskOps late", W = .5, H = .5 }] };
        var apply = Layouts.ApplyAsync(layout, 0, TimeSpan.FromSeconds(15), null, default);
        await Task.Delay(700);
        Assert.False(apply.IsCompleted);
        await WithWindows(["DeskOps late"], async () => Assert.Equal("done", (await apply).Single().Status));
    });

    [Fact]
    public async Task A_profile_starts_a_program_with_arguments_in_its_folder()
    {
        var steps = await Launcher.RunAsync(new()
        {
            Name = "Test",
            Items = [new() { Target = "cmd.exe", Arguments = "/c echo ok>started.txt", WorkingFolder = _work.Path, SkipIfRunning = false }, new() { Target = @"C:\no\such.exe" }, new() { Kind = "folder", Target = _work["none"] }],
        }, default);
        Assert.Equal(["done", "failed", "failed"], steps.Select(s => s.Status));
        for (var i = 0; i < 100 && !File.Exists(_work["started.txt"]); i++) await Task.Delay(50);
        Assert.True(File.Exists(_work["started.txt"]));
    }

    [Fact]
    public async Task A_running_program_is_not_started_twice()
    {
        var self = Environment.ProcessPath!;
        Assert.Equal("skip.running", (await Launcher.RunAsync(new() { Items = [new() { Target = self }] }, default)).Single().Detail!.Key);
    }

    [Fact]
    public async Task Stopping_a_profile_skips_the_waiting_items()
    {
        var steps = await Launcher.RunAsync(new() { Items = [new() { Target = "cmd.exe", DelaySeconds = 60 }] }, new CancellationTokenSource(100).Token);
        Assert.Equal("skip.stopped", steps.Single().Detail!.Key);
    }

    [Theory]
    [InlineData("file:///C:/Windows/notepad.exe")] [InlineData("javascript:alert(1)")] [InlineData("ms-settings:")] [InlineData("example.com")] [InlineData("https://")]
    public void Only_web_addresses_are_accepted(string url) => Assert.Throws<DeskException>(() => Launcher.CheckUrl(url));

    [Fact]
    public void Start_menu_links_are_read()
    {
        ShellLink.Write(_work["Tools Notepad.lnk"], Path.Combine(Environment.SystemDirectory, "notepad.exe"), "/p x");
        ShellLink.Write(_work["Gone.lnk"], @"C:\no\such.exe", "");
        var entry = Assert.Single(Launcher.StartMenu(_work.Path));
        Assert.Equal(("Tools Notepad", "/p x"), (entry.Name, entry.Arguments));
        Assert.EndsWith("notepad.exe", entry.Target, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Start_with_Windows_is_one_link_that_comes_and_goes()
    {
        var a = new Autostart(_work.Path, Environment.ProcessPath!);
        Assert.False(a.Enabled);
        a.Set(true);
        Assert.True(a.Enabled);
        Assert.Equal("--tray", ShellLink.Read(_work["DeskOps.lnk"]).Arguments);
        Assert.False(new Autostart(_work.Path, @"C:\elsewhere\DeskOps.exe").Enabled);
        a.Set(false);
        Assert.Empty(_work.Tree());
    }
}
