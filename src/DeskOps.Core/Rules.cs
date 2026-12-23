using System.Globalization;
using System.IO.Enumeration;
using System.Security.Cryptography;
using System.Text;

namespace DeskOps.Core;

/// <summary>What will happen to one file. Skip is a reason key when the file stays where it is.</summary>
public sealed record PlanItem(string From, string To, string Action, int Line, long Size, DateTime Modified, string? Skip);
public sealed record Plan(string Id, string RuleId, string RuleName, string Version, string Folder, List<PlanItem> Items, int Unmatched);

/// <summary>
/// File rules in two halves: <see cref="Preview"/> only reads and says what would happen,
/// <see cref="Apply"/> does exactly that and leaves out every file that changed in between.
/// </summary>
public static class Rules
{
    public const int MaxFiles = 20_000;
    private static readonly string[] Unfinished = [".part", ".partial", ".crdownload", ".download", ".opdownload", ".tmp"];
    public static readonly string[] Tokens = ["name", "ext", "year", "month", "day", "date"];

    /// <summary>Identifies what a rule does. The name is left out: renaming a rule does not change its effect.</summary>
    public static string Version(FileRule rule) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Json.Write(new { rule.Folder, rule.Subfolders, rule.Lines }))));

    public static Plan Preview(FileRule rule, DateTime nowUtc, CancellationToken stop = default)
    {
        Validation.Check(rule);
        var folder = Files.Full(rule.Folder);
        Files.RefuseProtected(folder);
        if (!Directory.Exists(folder)) throw new DeskException("error.folderMissing", ("path", folder));

        // Junctions are not followed: they could lead out of the folder or back into it.
        var options = new EnumerationOptions { RecurseSubdirectories = rule.Subfolders, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System | FileAttributes.Hidden };
        var files = new DirectoryInfo(folder).EnumerateFiles("*", options).Take(MaxFiles + 1).ToList();
        if (files.Count > MaxFiles) throw new DeskException("error.tooManyFiles", ("max", $"{MaxFiles}"));
        files.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.FullName, b.FullName));

        var items = new List<PlanItem>();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // targets that were checked already
        var unmatched = 0;
        foreach (var file in files)
        {
            stop.ThrowIfCancellationRequested();
            var index = rule.Lines.FindIndex(l => Fits(l, file, nowUtc));
            if (index < 0) { unmatched++; continue; }
            if (Plan(rule.Lines[index], index, file, folder, taken, allowed) is { } item)
            {
                items.Add(item);
                if (item.Skip is null && item.To.Length > 0) taken.Add(item.To);
            }
        }
        return new(Ids.New(), rule.Id, rule.Name, Version(rule), folder, items, unmatched);
    }

    internal static bool Fits(RuleLine line, FileInfo file, DateTime nowUtc) =>
        Patterns(line.Pattern).Any(p => FileSystemName.MatchesSimpleExpression(p, file.Name))
        && (line.Contains.Length == 0 || Path.GetFileNameWithoutExtension(file.Name).Has(line.Contains))
        && (line.OlderThanDays == 0 || nowUtc - file.LastWriteTimeUtc >= TimeSpan.FromDays(line.OlderThanDays))
        && (line.LargerThanMb == 0 || file.Length >= line.LargerThanMb * 1024L * 1024L);

    internal static string[] Patterns(string text) => text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Null means that the file already is where the line wants it.</summary>
    private static PlanItem? Plan(RuleLine line, int index, FileInfo file, string folder, HashSet<string> taken, HashSet<string> allowed)
    {
        PlanItem Item(string to, string? skip = null) => new(file.FullName, to, line.Action, index, file.Length, file.LastWriteTimeUtc, skip);
        if (Unfinished.Contains(file.Extension, StringComparer.OrdinalIgnoreCase)) return Item("", "skip.unfinished");
        if (line.Action == "recycle") return Item("");

        var target = file.DirectoryName!;
        if (line.Action != "rename")
        {
            // A file called "...txt" has the name ".."; filled into {name} it must not lead to the parent folder.
            var expanded = Expand(Environment.ExpandEnvironmentVariables(line.Destination), file);
            if (!expanded[Path.GetPathRoot(expanded)!.Length..].Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries).All(IsFileName)) return Item(expanded, "skip.nameInvalid");
            target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(folder, expanded)));
            if (allowed.Add(target)) Files.RefuseProtected(target);
        }
        var stem = Path.GetFileNameWithoutExtension(file.Name);
        var wanted = line.NewName.Length == 0 || HasName(line.NewName, file, stem) ? stem : Expand(line.NewName, file).Trim();
        var to = Path.Combine(target, wanted + file.Extension);
        if (to.Equals(file.FullName, StringComparison.OrdinalIgnoreCase)) return null;
        if (wanted.Length + file.Extension.Length > 255 || !IsFileName(wanted + file.Extension)) return Item(to, "skip.nameInvalid");
        if (File.Exists(target)) return Item(to, "skip.folderIsFile");
        // A copy that was made earlier is not made again.
        if (line.Action == "copy" && new FileInfo(to) is { Exists: true } done && done.Length == file.Length && done.LastWriteTimeUtc == file.LastWriteTimeUtc) return null;
        if (Path.Exists(to) || taken.Contains(to))
        {
            if (line.IfExists == "skip") return Item(to, "skip.exists");
            to = Files.Free(to, taken);
        }
        return Item(to);
    }

    /// <summary>True when the file already carries the wanted name, so that a daily run does not add the date again and again.</summary>
    private static bool HasName(string template, FileInfo file, string stem)
    {
        var parts = template.Split("{name}", 2);
        if (parts.Length == 1) return System.Text.RegularExpressions.Regex.IsMatch(stem, "^" + System.Text.RegularExpressions.Regex.Escape(Expand(template, file)) + @"( \(\d+\))?$");
        string before = Expand(parts[0], file).TrimStart(), after = Expand(parts[1], file).TrimEnd();
        return before.Length + after.Length > 0 && stem.Length > before.Length + after.Length
            && stem.StartsWith(before, StringComparison.OrdinalIgnoreCase) && stem.EndsWith(after, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsFileName(string name) =>
        name.Length > 0 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name.TrimEnd('.', ' ') == name && name.TrimStart() == name;

    internal static string Expand(string template, FileInfo file)
    {
        var day = file.LastWriteTime;
        string F(string format) => day.ToString(format, CultureInfo.InvariantCulture);
        return System.Text.RegularExpressions.Regex.Replace(template, @"\{(\w+)\}", m => m.Groups[1].Value switch
        {
            "name" => Path.GetFileNameWithoutExtension(file.Name),
            "ext" => file.Extension.Length > 1 ? file.Extension[1..].ToLowerInvariant() : "none",
            "year" => F("yyyy"), "month" => F("MM"), "day" => F("dd"), "date" => F("yyyy-MM-dd"),
            _ => m.Value,
        });
    }

    public static List<Step> Apply(Plan plan, string run, Store store, Action<int>? progress, CancellationToken stop)
    {
        var steps = new List<Step>();
        foreach (var item in plan.Items)
        {
            if (item.Skip is { } reason) { steps.Add(new("skipped", item.From, Message.Of(reason, ("path", item.To)))); continue; }
            if (stop.IsCancellationRequested) { steps.Add(new("skipped", item.From, Message.Of("skip.stopped"))); continue; }
            long entry = 0;
            try
            {
                var now = new FileInfo(item.From);
                if (!now.Exists || now.Length != item.Size || now.LastWriteTimeUtc != item.Modified) { steps.Add(new("skipped", item.From, Message.Of("skip.changed"))); continue; }
                if (item.To.Length > 0 && Path.Exists(item.To)) { steps.Add(new("skipped", item.From, Message.Of("skip.exists", ("path", item.To)))); continue; }
                var target = item.To.Length > 0 ? Path.GetDirectoryName(item.To)! : null;
                // Looked at again right before the operation: a folder could have become a link since the preview.
                Files.RefuseProtected(Path.GetDirectoryName(item.From)!);
                if (target is not null) Files.RefuseProtected(target);
                var made = 0;
                for (var f = target; f is not null && !Directory.Exists(f); f = Path.GetDirectoryName(f)) made++;
                entry = store.Begin(run, item.Action, item.From, item.To, item.Size, item.Modified, made);
                if (made > 0) { Directory.CreateDirectory(target!); Files.RefuseProtected(target!); }
                switch (item.Action)
                {
                    case "copy": Files.Copy(item.From, item.To); break;
                    case "recycle": Files.Recycle(item.From); break;
                    default: Files.Move(item.From, item.To); break;
                }
                store.SetState(entry, "done");
                steps.Add(new("done", item.From, Message.Of($"did.{item.Action}", ("path", item.To))));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DeskException)
            {
                if (entry != 0) store.SetState(entry, "failed");
                steps.Add(new("failed", item.From, DeskException.Describe(ex)));
            }
            if (steps.Count % 25 == 0) progress?.Invoke(steps.Count);
        }
        return steps;
    }

    /// <summary>Takes a run back, newest operation first. Files that were changed or replaced since then stay untouched.</summary>
    public static List<Step> Undo(string run, Store store)
    {
        var steps = new List<Step>();
        foreach (var e in store.Journal(run).Where(e => e.State == "done").Reverse())
        {
            if (e.Action == "recycle") { steps.Add(new("skipped", e.From, Message.Of("undo.recycle"))); continue; }
            var now = new FileInfo(e.To);
            if (!now.Exists || now.Length != e.Size || now.LastWriteTimeUtc != e.Modified) { steps.Add(new("skipped", e.To, Message.Of("skip.changed"))); continue; }
            try
            {
                Files.RefuseProtected(Path.GetDirectoryName(e.To)!);
                Files.RefuseProtected(Path.GetDirectoryName(e.From)!);
                if (e.Action == "copy") Files.Recycle(e.To);
                else
                {
                    if (Path.Exists(e.From)) { steps.Add(new("skipped", e.To, Message.Of("skip.exists", ("path", e.From)))); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(e.From)!);
                    Files.Move(e.To, e.From);
                }
                store.SetState(e.Id, "undone");
                steps.Add(new("done", e.To, e.Action == "copy" ? Message.Of("undo.copy") : Message.Of("undo.move", ("path", e.From))));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DeskException) { steps.Add(new("failed", e.To, DeskException.Describe(ex))); }
        }
        // Folders that the run had created are removed when nothing is left in them.
        foreach (var e in store.Journal(run).Where(e => e.MadeFolders > 0).Reverse())
            try
            {
                var folder = Path.GetDirectoryName(e.To);
                for (var i = 0; i < e.MadeFolders && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any(); i++, folder = Path.GetDirectoryName(folder)) Directory.Delete(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* an empty folder that stays does no harm */ }
        return steps;
    }

    /// <summary>After a crash or power cut: looks at the disk to find out which started operations were finished.</summary>
    public static void Settle(Store store)
    {
        foreach (var e in store.Unfinished())
        {
            var gone = !File.Exists(e.From);
            var arrived = e.To.Length > 0 && new FileInfo(e.To) is { Exists: true } f && f.Length == e.Size && f.LastWriteTimeUtc == e.Modified;
            store.SetState(e.Id, e.Action switch { "copy" => arrived, "recycle" => gone, _ => gone && arrived } ? "done" : "failed");
        }
    }
}
