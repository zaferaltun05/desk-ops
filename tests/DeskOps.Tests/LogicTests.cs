using DeskOps.Core;

namespace DeskOps.Tests;

public sealed class LogicTests
{
    [Theory]
    [InlineData("alt+ctrl+1", "Ctrl+Alt+1")] [InlineData("Win + Shift + F12", "Shift+Win+F12")] [InlineData("ctrl+num5", "Ctrl+Num5")]
    public void Keys_are_brought_into_one_form(string text, string expected) => Assert.Equal(expected, KeyChord.Parse(text).ToString());

    [Theory]
    [InlineData("A")] [InlineData("Shift+A")] [InlineData("Ctrl+")] [InlineData("Ctrl+Alt")] [InlineData("Ctrl+Ctrl+A")] [InlineData("Ctrl+A+B")] [InlineData("")] [InlineData("Ctrl+C")] [InlineData("Alt+F4")]
    public void Dangerous_or_incomplete_keys_are_refused(string text) => Assert.Throws<DeskException>(() => KeyChord.Parse(text));

    [Theory]
    [InlineData("tr-TR")] [InlineData("en-US")]
    public void Search_ignores_case_in_every_language(string culture)
    {
        System.Globalization.CultureInfo.CurrentCulture = new(culture);
        Assert.True("invoice march".Has("INVOICE") && "INVOICE".Has("invoice") && !"march".Has("may"));
        if (culture == "tr-TR") Assert.True("ISI RAPORU".Has("ısı") && "istanbul".Has("İSTANBUL"));
    }

    // ---- time ------------------------------------------------------------------------------------

    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
    private static DateTimeOffset At(string text) => DateTimeOffset.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("daily", "09:00", "2026-03-10T08:00+01:00", "2026-03-10T09:00+01:00")]
    [InlineData("daily", "09:00", "2026-03-10T09:00+01:00", "2026-03-11T09:00+01:00")]
    [InlineData("daily", "02:30", "2026-03-28T12:00+01:00", "2026-03-29T03:00+02:00")] // the hour that does not exist
    [InlineData("daily", "02:30", "2026-10-24T12:00+02:00", "2026-10-25T02:30+02:00")] // the hour that exists twice
    [InlineData("weekly", "09:00", "2026-03-10T10:00+01:00", "2026-03-16T09:00+01:00")]
    public void Next_start(string kind, string time, string after, string expected) =>
        Assert.Equal(At(expected), Schedule.Next(new() { Kind = kind, Time = time, Days = [DayOfWeek.Monday] }, At(after), Berlin));

    [Fact]
    public void A_single_date_happens_once()
    {
        var s = new ScheduleItem { Kind = "once", Date = "2026-03-11", Time = "07:15" };
        Assert.Equal(At("2026-03-11T07:15+01:00"), Schedule.Next(s, At("2026-03-10T00:00+01:00"), Berlin));
        Assert.Null(Schedule.Next(s, At("2026-03-11T07:15+01:00"), Berlin));
    }

    // ---- window arithmetic -----------------------------------------------------------------------

    private static readonly Screen Main = new("DISPLAY1", new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), true);
    private static readonly Screen Left = new("DISPLAY2", new(-2560, -200, 2560, 1440), new(-2560, -200, 2560, 1400), false);

    [Fact]
    public void A_place_survives_another_resolution()
    {
        var place = Layouts.Describe(new(1, "a.exe", "A", new(960, 0, 960, 1040), "normal", 1), [Main]);
        Assert.Equal((0.5, 0, 0.5, 1), (place.X, place.Y, place.W, place.H));
        Assert.Equal(new Rect(960, 0, 960, 1040), Layouts.Target(place, [Main]));
        Assert.Equal(new Rect(-1280, -200, 1280, 1400), Layouts.Target(place, [Left]));
    }

    [Fact]
    public void Screens_left_of_the_primary_work_and_a_missing_one_falls_back()
    {
        var place = Layouts.Describe(new(1, "a.exe", "A", new(-2000, 0, 800, 600), "normal", 1), [Main, Left]);
        Assert.Equal(1, place.Screen);
        Assert.InRange(Layouts.Target(place, [Main, Left]).X, -2001, -1999);
        var t = Layouts.Target(place, [Main]);
        Assert.True(t.X >= 0 && t.X + t.W <= 1920 && t.Y >= 0 && t.Y + t.H <= 1040);
    }

    [Fact]
    public void A_window_outside_every_screen_is_brought_back() =>
        Assert.Equal(new Rect(960, 0, 960, 1040), Layouts.Target(new() { X = 1.8, Y = -1, W = .5, H = 1 }, [Main]));

    [Fact]
    public void Windows_of_one_program_go_to_the_nearest_place_and_titles_choose_first()
    {
        OpenWindow W(nint h, string title, int x) => new(h, "Edit.exe", title, new(x, 0, 900, 1000), "normal", 1);
        List<PlacedWindow> places = [new() { App = "edit.exe", X = 0 }, new() { App = "edit.exe", X = .5 }, new() { App = "edit.exe", X = 0, TitleContains = "notes" }];
        var match = Layouts.Match(places, [W(1, "right", 1000), W(2, "My Notes", 0), W(3, "left", 10)], [Main]);
        Assert.Equal([3, 1, 2], match.Select(m => (int)m!.Handle));
        Assert.Equal(2, Layouts.Match(places, [W(1, "a", 0), W(2, "b", 0)], [Main]).Count(m => m is not null));
    }

    [Fact]
    public void Window_commands()
    {
        var w = new Rect(100, 100, 800, 600);
        Assert.Equal(new Rect(960, 0, 960, 1040), Layouts.Command("rightHalf", w, [Main, Left]));
        Assert.Null(Layouts.Command("maximize", w, [Main]));
        Assert.Equal(1, Layouts.ScreenOf(Layouts.Command("nextScreen", w, [Main, Left])!.Value, [Main, Left]));
        Assert.Equal(w, Layouts.Command("nextScreen", w, [Main]));
        Assert.All(Layouts.WindowCommands, c => Layouts.Command(c, w, [Main, Left]));
        Assert.Throws<DeskException>(() => Layouts.Command("nope", w, [Main]));
    }
}
