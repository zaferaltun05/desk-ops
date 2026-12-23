using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeskOps.Core;

public interface IItem
{
    string Id { get; set; }
    string Name { get; set; }
}

/// <summary>Programs, files, folders and web pages that open together, optionally followed by a window layout.</summary>
public sealed class Profile : IItem
{
    public string Id { get; set; } = Ids.New();
    public string Name { get; set; } = "";
    public List<LaunchItem> Items { get; set; } = [];
    /// <summary>Layout that is applied once the windows are open; empty for none.</summary>
    public string Layout { get; set; } = "";
}

public sealed class LaunchItem
{
    /// <summary>app, file, folder or url.</summary>
    public string Kind { get; set; } = "app";
    public string Target { get; set; } = "";
    public string Arguments { get; set; } = "";
    public string WorkingFolder { get; set; } = "";
    /// <summary>Pause before this item starts.</summary>
    public int DelaySeconds { get; set; }
    public bool SkipIfRunning { get; set; } = true;
}

/// <summary>Sorts the files of one folder. The first line that fits a file decides what happens to it.</summary>
public sealed class FileRule : IItem
{
    public string Id { get; set; } = Ids.New();
    public string Name { get; set; } = "";
    public string Folder { get; set; } = "";
    public bool Subfolders { get; set; }
    public List<RuleLine> Lines { get; set; } = [];
}

public sealed class RuleLine
{
    /// <summary>Name patterns separated by semicolons, for example *.jpg;*.png.</summary>
    public string Pattern { get; set; } = "*";
    public string Contains { get; set; } = "";
    public int OlderThanDays { get; set; }
    public int LargerThanMb { get; set; }
    /// <summary>move, copy, rename or recycle.</summary>
    public string Action { get; set; } = "move";
    /// <summary>Folder for move and copy; relative to the folder of the rule or a full path. May contain {year} and similar.</summary>
    public string Destination { get; set; } = "";
    /// <summary>New name without extension; empty keeps the name.</summary>
    public string NewName { get; set; } = "";
    /// <summary>number (adds " (2)") or skip. Existing files are never replaced.</summary>
    public string IfExists { get; set; } = "number";
}

/// <summary>Window positions as shares of the work area of a screen, so they also fit another resolution.</summary>
public sealed class Layout : IItem
{
    public string Id { get; set; } = Ids.New();
    public string Name { get; set; } = "";
    public List<Screen> Screens { get; set; } = [];
    public List<PlacedWindow> Windows { get; set; } = [];
}

/// <summary>A screen in physical pixels. The work area excludes the taskbar.</summary>
public sealed record Screen(string Name, Rect Bounds, Rect Work, bool Primary);
public readonly record struct Rect(int X, int Y, int W, int H);

public sealed class PlacedWindow
{
    /// <summary>File name of the program, for example notepad.exe.</summary>
    public string App { get; set; } = "";
    public string TitleContains { get; set; } = "";
    public int Screen { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; } = 0.5;
    public double H { get; set; } = 1;
    /// <summary>normal, maximized or minimized.</summary>
    public string State { get; set; } = "normal";
}

/// <summary>What a shortcut or a schedule starts: profile, rule, layout, window, remind or show.</summary>
public sealed class DeskAction
{
    public string Kind { get; set; } = "profile";
    /// <summary>Id of the profile, rule or layout, the window command, or the text of the reminder.</summary>
    public string Value { get; set; } = "";
}

public sealed class Shortcut : IItem
{
    public string Id { get; set; } = Ids.New();
    public string Name { get; set; } = "";
    public string Keys { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public DeskAction Action { get; set; } = new();
}

public sealed class ScheduleItem : IItem
{
    public string Id { get; set; } = Ids.New();
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    /// <summary>once, interval, daily, weekly or start (when DeskOps starts).</summary>
    public string Kind { get; set; } = "daily";
    public string Date { get; set; } = "";
    public string Time { get; set; } = "09:00";
    public List<DayOfWeek> Days { get; set; } = [];
    public int Minutes { get; set; } = 60;
    /// <summary>Run late when the computer was off or asleep at the planned time.</summary>
    public bool CatchUp { get; set; } = true;
    public DeskAction Action { get; set; } = new();
}

/// <summary>One line in the history. Steps hold the details that the interface translates.</summary>
public sealed record Run(string Id, string Kind, string Name, string Trigger, DateTimeOffset Started, string Status, List<Step> Steps, bool CanUndo);
public sealed record Step(string Status, string Subject, Message? Detail = null);

public static class Ids
{
    public static string New() => Guid.NewGuid().ToString("N")[..12];
}

/// <summary>A message key plus values; the interface turns it into a sentence in the chosen language.</summary>
public sealed record Message(string Key, Dictionary<string, string> Args)
{
    public static Message Of(string key, params (string Name, string Value)[] args) => new(key, args.ToDictionary(a => a.Name, a => a.Value));
}

public sealed class DeskException(string key, params (string Name, string Value)[] args) : Exception(key)
{
    public Message Info { get; } = Core.Message.Of(key, args);

    /// <summary>Known problems keep their own message, everything else becomes "error.system" with the text of Windows.</summary>
    public static Message Describe(Exception ex) => ex is DeskException d ? d.Info : Core.Message.Of("error.system", ("detail", ex.Message));
}

public static class Search
{
    /// <summary>Ignores case by the rules of the user's language and by the plain rules: on a Turkish Windows both "INVOICE" and "invoice" and "ISI" and "ısı" belong together.</summary>
    public static bool Has(this string text, string part) =>
        text.Contains(part, StringComparison.CurrentCultureIgnoreCase) || text.Contains(part, StringComparison.OrdinalIgnoreCase);
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        MaxDepth = 32,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, Options) ?? throw new JsonException("Empty document");
}
