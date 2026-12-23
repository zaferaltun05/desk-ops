namespace DeskOps.Core;

/// <summary>The arithmetic of window layouts; free of Windows calls so that every screen setup can be tested.</summary>
public static class Layouts
{
    public static readonly string[] WindowCommands = ["leftHalf", "rightHalf", "topHalf", "bottomHalf", "leftThird", "middleThird", "rightThird", "center", "maximize", "nextScreen"];

    /// <summary>A window as shares of the work area of the screen that holds its centre.</summary>
    public static PlacedWindow Describe(OpenWindow window, IReadOnlyList<Screen> screens)
    {
        var index = ScreenOf(window.Bounds, screens);
        var area = screens[index].Work;
        static double Share(double value) => Math.Round(value, 4);
        return new()
        {
            App = window.App, Screen = index, State = window.State,
            X = Share((double)(window.Bounds.X - area.X) / area.W), Y = Share((double)(window.Bounds.Y - area.Y) / area.H),
            W = Share((double)window.Bounds.W / area.W), H = Share((double)window.Bounds.H / area.H),
        };
    }

    public static int ScreenOf(Rect r, IReadOnlyList<Screen> screens)
    {
        long x = r.X + r.W / 2, y = r.Y + r.H / 2;
        long Distance(Rect s)
        {
            long dx = Math.Max(Math.Max(s.X - x, x - (s.X + s.W - 1)), 0), dy = Math.Max(Math.Max(s.Y - y, y - (s.Y + s.H - 1)), 0);
            return dx * dx + dy * dy;
        }
        return Enumerable.Range(0, screens.Count).MinBy(i => Distance(screens[i].Bounds));
    }

    /// <summary>The place in pixels. A screen that is not connected any more is replaced by the primary one, and a window never ends up out of reach.</summary>
    public static Rect Target(PlacedWindow w, IReadOnlyList<Screen> screens)
    {
        var area = (w.Screen >= 0 && w.Screen < screens.Count ? screens[w.Screen] : screens[0]).Work;
        int width = Math.Clamp((int)Math.Round(w.W * area.W), 120, area.W), height = Math.Clamp((int)Math.Round(w.H * area.H), 80, area.H);
        int x = area.X + (int)Math.Round(w.X * area.W), y = area.Y + (int)Math.Round(w.Y * area.H);
        return new(Math.Clamp(x, area.X, area.X + area.W - width), Math.Clamp(y, area.Y, area.Y + area.H - height), width, height);
    }

    /// <summary>Finds an open window for each place. Several windows of one program each go to the place nearest to them.</summary>
    public static OpenWindow?[] Match(IReadOnlyList<PlacedWindow> places, IReadOnlyList<OpenWindow> open, IReadOnlyList<Screen> screens)
    {
        var result = new OpenWindow?[places.Count];
        var free = open.ToList();
        // Places that ask for a title choose first; otherwise a general place could take their window.
        var pairs = from i in Enumerable.Range(0, places.Count)
                    let place = places[i]
                    let target = Target(place, screens)
                    from window in open
                    where place.App.Equals(window.App, StringComparison.OrdinalIgnoreCase) && window.Title.Has(place.TitleContains)
                    let dx = (long)(window.Bounds.X - target.X)
                    let dy = (long)(window.Bounds.Y - target.Y)
                    orderby place.TitleContains.Length == 0, dx * dx + dy * dy
                    select (i, window);
        foreach (var (i, window) in pairs)
            if (result[i] is null && free.Remove(window)) result[i] = window;
        return result;
    }

    /// <summary>Where a window command puts the window; null means maximize.</summary>
    public static Rect? Command(string command, Rect window, IReadOnlyList<Screen> screens)
    {
        var index = ScreenOf(window, screens);
        var a = screens[index].Work;
        Rect Part(double x, double y, double w, double h) => new(a.X + (int)Math.Round(a.W * x), a.Y + (int)Math.Round(a.H * y), (int)Math.Round(a.W * w), (int)Math.Round(a.H * h));
        switch (command)
        {
            case "leftHalf": return Part(0, 0, .5, 1);
            case "rightHalf": return Part(.5, 0, .5, 1);
            case "topHalf": return Part(0, 0, 1, .5);
            case "bottomHalf": return Part(0, .5, 1, .5);
            case "leftThird": return Part(0, 0, 1 / 3d, 1);
            case "middleThird": return Part(1 / 3d, 0, 1 / 3d, 1);
            case "rightThird": return Part(2 / 3d, 0, 1 / 3d, 1);
            case "center": return Part(.15, .1, .7, .8);
            case "maximize": return null;
            case "nextScreen":
                var next = screens[(index + 1) % screens.Count].Work;
                int w = Math.Min(window.W * next.W / a.W, next.W), h = Math.Min(window.H * next.H / a.H, next.H);
                return new(Math.Clamp(next.X + (window.X - a.X) * next.W / a.W, next.X, next.X + next.W - w), Math.Clamp(next.Y + (window.Y - a.Y) * next.H / a.H, next.Y, next.Y + next.H - h), w, h);
            default: throw new DeskException("error.actionInvalid");
        }
    }

    /// <summary>Applies a layout. With a waiting time, windows of programs that are still starting are placed as they appear.</summary>
    public static async Task<List<Step>> ApplyAsync(Layout layout, int ownProcess, TimeSpan wait, Action<OpenWindow>? before, CancellationToken stop)
    {
        var steps = new Step?[layout.Windows.Count];
        var placed = new HashSet<nint>();
        var end = DateTime.UtcNow + wait;
        while (true)
        {
            var screens = DesktopWindows.Screens();
            var open = DesktopWindows.List(ownProcess).Where(w => !placed.Contains(w.Handle)).ToList();
            var todo = Enumerable.Range(0, steps.Length).Where(i => steps[i] is null).ToList();
            var found = Match([.. todo.Select(i => layout.Windows[i])], open, screens);
            for (var n = 0; n < todo.Count; n++)
            {
                if (found[n] is not { } window) continue;
                var place = layout.Windows[todo[n]];
                var target = Target(place, screens);
                placed.Add(window.Handle);
                try
                {
                    before?.Invoke(window);
                    var got = DesktopWindows.Place(window.Handle, target, place.State);
                    var near = Math.Abs(got.X - target.X) + Math.Abs(got.Y - target.Y) + Math.Abs(got.W - target.W) + Math.Abs(got.H - target.H) <= 24;
                    steps[todo[n]] = place.Screen >= screens.Count ? new("done", place.App, Message.Of("did.placedOther"))
                        : near || place.State != "normal" ? new("done", place.App, Message.Of("did.placed")) : new("done", place.App, Message.Of("did.placedNear"));
                }
                catch (DeskException ex) { steps[todo[n]] = new("failed", place.App, ex.Info); }
            }
            if (steps.All(s => s is not null) || DateTime.UtcNow >= end || stop.IsCancellationRequested) break;
            try { await Task.Delay(300, stop); } catch (OperationCanceledException) { break; }
        }
        return [.. steps.Select((s, i) => s ?? new("skipped", layout.Windows[i].App, Message.Of("skip.notOpen")))];
    }
}
