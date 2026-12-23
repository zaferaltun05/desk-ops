using System.Globalization;
using System.Text.RegularExpressions;

namespace DeskOps.Core;

/// <summary>Checks everything before it is stored, whether it comes from the window or from an imported file.</summary>
public static partial class Validation
{
    public const int MaxName = 80, MaxText = 2000, MaxEntries = 100;

    private static void Require(bool ok, string key, params (string, string)[] args) { if (!ok) throw new DeskException(key, args); }
    private static void Name(IItem item)
    {
        item.Name = item.Name.Trim();
        Require(item.Name.Length is > 0 and <= MaxName && !item.Name.Any(char.IsControl), "error.nameMissing", ("max", $"{MaxName}"));
        Require(IdPattern().IsMatch(item.Id), "error.dataInvalid");
    }
    private static void Text(params string[] texts) => Require(texts.All(t => t is not null && t.Length <= MaxText && !t.Any(char.IsControl)), "error.textInvalid", ("max", $"{MaxText}"));

    public static void Check(Profile p)
    {
        Name(p);
        Require(p.Items.Count > 0, "error.profileEmpty");
        Require(p.Items.Count <= MaxEntries, "error.tooMany", ("max", $"{MaxEntries}"));
        foreach (var i in p.Items)
        {
            Require(i.Kind is "app" or "file" or "folder" or "url", "error.dataInvalid");
            Text(i.Target, i.Arguments, i.WorkingFolder, p.Layout);
            Require(i.Target.Trim().Length > 0, "error.targetEmpty");
            if (i.Kind == "url") Launcher.CheckUrl(i.Target);
            Require(i.DelaySeconds is >= 0 and <= 300, "error.delayInvalid", ("max", "300"));
        }
    }

    public static void Check(FileRule r)
    {
        Name(r);
        Text(r.Folder);
        Require(r.Folder.Trim().Length > 0, "error.folderEmpty");
        Files.RefuseProtectedName(Files.Full(r.Folder));
        Require(r.Lines.Count > 0, "error.ruleEmpty");
        Require(r.Lines.Count <= MaxEntries, "error.tooMany", ("max", $"{MaxEntries}"));
        foreach (var l in r.Lines)
        {
            Text(l.Pattern, l.Contains, l.Destination, l.NewName);
            Require(l.Action is "move" or "copy" or "rename" or "recycle" && l.IfExists is "number" or "skip", "error.dataInvalid");
            Require(Rules.Patterns(l.Pattern).Length > 0 && l.Pattern.IndexOfAny(['\\', '/', ':', '"', '<', '>', '|']) < 0, "error.patternInvalid", ("value", l.Pattern));
            Require(l.OlderThanDays is >= 0 and <= 36500 && l.LargerThanMb is >= 0 and <= 1_000_000, "error.numberInvalid");
            if (l.Action is "move" or "copy")
            {
                Require(l.Destination.Trim().Length > 0, "error.destinationEmpty");
                Destination(l.Destination.Trim());
            }
            if (l.Action == "rename") Require(l.NewName.Trim().Length > 0, "error.newNameEmpty");
            if (l.Action != "recycle" && l.NewName.Length > 0)
            {
                Tokens(l.NewName);
                Require(Rules.IsFileName(TokenPattern().Replace(l.NewName, "x").Trim()), "error.fileNameInvalid", ("value", l.NewName));
            }
        }
    }

    private static void Destination(string text)
    {
        Tokens(text);
        var plain = TokenPattern().Replace(Environment.ExpandEnvironmentVariables(text), "x");
        var root = Path.GetPathRoot(plain)!;
        // "C:folder" and "\folder" depend on the current drive and folder.
        Require(root.Length == 0 || Path.IsPathFullyQualified(plain), "error.pathRelative", ("path", text));
        Require(plain[root.Length..].Split('\\', '/').Where(s => s.Length > 0).All(Rules.IsFileName), "error.destinationInvalid", ("value", text));
    }

    private static void Tokens(string text)
    {
        foreach (Match m in TokenPattern().Matches(text)) Require(Rules.Tokens.Contains(m.Groups[1].Value), "error.tokenUnknown", ("value", m.Value));
    }

    public static void Check(Layout l)
    {
        Name(l);
        Require(l.Windows.Count > 0, "error.layoutEmpty");
        Require(l.Windows.Count <= MaxEntries && l.Screens.Count is > 0 and <= 16, "error.tooMany", ("max", $"{MaxEntries}"));
        Require(l.Screens.All(s => s.Work.W is > 0 and < 100_000 && s.Work.H is > 0 and < 100_000 && s.Bounds.W is > 0 and < 100_000 && s.Bounds.H is > 0 and < 100_000 && s.Name.Length < 100), "error.dataInvalid");
        foreach (var w in l.Windows)
        {
            Text(w.App, w.TitleContains);
            Require(Rules.IsFileName(w.App) && w.State is "normal" or "maximized" or "minimized" && w.Screen >= 0 && w.Screen < l.Screens.Count, "error.dataInvalid");
            Require(new[] { w.X, w.Y, w.W, w.H }.All(double.IsFinite) && w.W is > 0 and <= 1.5 && w.H is > 0 and <= 1.5 && Math.Abs(w.X) <= 2 && Math.Abs(w.Y) <= 2, "error.placeInvalid");
        }
    }

    public static void Check(Shortcut s)
    {
        Name(s);
        s.Keys = KeyChord.Parse(s.Keys).ToString();
        Require(s.Action.Kind is "profile" or "rule" or "layout" or "window" or "show", "error.actionInvalid");
        Action(s.Action);
    }

    public static void Check(ScheduleItem s)
    {
        Name(s);
        Require(s.Action.Kind is "profile" or "rule" or "layout" or "remind", "error.actionInvalid");
        Action(s.Action);
        Require(s.Kind is "once" or "interval" or "daily" or "weekly" or "start", "error.dataInvalid");
        if (s.Kind == "interval") Require(s.Minutes is >= 1 and <= 10_080, "error.minutesInvalid", ("max", "10080"));
        if (s.Kind is "once" or "daily" or "weekly") Require(TimeOnly.TryParseExact(s.Time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _), "error.timeInvalid");
        if (s.Kind == "once") Require(DateOnly.TryParseExact(s.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _), "error.dateInvalid");
        if (s.Kind == "weekly") Require(s.Days.Count > 0 && s.Days.All(Enum.IsDefined), "error.daysEmpty");
    }

    private static void Action(DeskAction a)
    {
        Text(a.Value);
        if (a.Kind == "window") Require(Layouts.WindowCommands.Contains(a.Value), "error.actionInvalid");
        else if (a.Kind != "show") Require(a.Value.Trim().Length > 0, a.Kind == "remind" ? "error.reminderEmpty" : "error.actionEmpty");
    }

    [GeneratedRegex(@"^[0-9a-zA-Z_-]{1,40}$")] private static partial Regex IdPattern();
    [GeneratedRegex(@"\{([^{}]*)\}")] private static partial Regex TokenPattern();
}
