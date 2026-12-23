using System.ComponentModel;
using System.Diagnostics;

namespace DeskOps.Core;

public sealed record StartMenuEntry(string Name, string Target, string Arguments);

/// <summary>Starts the items of a profile, one after the other.</summary>
public static class Launcher
{
    public static async Task<List<Step>> RunAsync(Profile profile, CancellationToken stop)
    {
        var steps = new List<Step>();
        foreach (var item in profile.Items)
        {
            try
            {
                if (item.DelaySeconds > 0) await Task.Delay(TimeSpan.FromSeconds(item.DelaySeconds), stop);
                stop.ThrowIfCancellationRequested();
                steps.Add(Start(item));
            }
            catch (OperationCanceledException) { steps.Add(new("skipped", item.Target, Message.Of("skip.stopped"))); }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { steps.Add(new("skipped", item.Target, Message.Of("skip.refused"))); }
            catch (Exception ex) when (ex is Win32Exception or DeskException or IOException or InvalidOperationException) { steps.Add(new("failed", item.Target, DeskException.Describe(ex))); }
        }
        return steps;
    }

    private static Step Start(LaunchItem item)
    {
        if (item.Kind == "url")
        {
            Open(new(CheckUrl(item.Target)));
            return new("done", item.Target, Message.Of("did.opened"));
        }
        var target = Resolve(item);
        if (item.Kind == "app" && item.SkipIfRunning && IsRunning(target)) return new("skipped", item.Target, Message.Of("skip.running"));
        var info = new ProcessStartInfo(target);
        if (item.Kind == "app")
        {
            info.Arguments = Environment.ExpandEnvironmentVariables(item.Arguments);
            var folder = item.WorkingFolder.Length > 0 ? Files.Full(item.WorkingFolder) : Path.GetDirectoryName(target)!;
            if (!Directory.Exists(folder)) throw new DeskException("error.folderMissing", ("path", folder));
            info.WorkingDirectory = folder;
        }
        Open(info);
        return new("done", item.Target, Message.Of(item.Kind == "app" ? "did.started" : "did.opened"));
    }

    /// <summary>Goes through the Windows shell, so shortcuts, documents and the administrator question work as in Explorer.</summary>
    private static void Open(ProcessStartInfo info)
    {
        info.UseShellExecute = true;
        using var _ = Process.Start(info);
    }

    /// <summary>The full path of an item. A bare program name such as notepad.exe is looked up in the system path, never in the current folder.</summary>
    public static string Resolve(LaunchItem item)
    {
        var text = Environment.ExpandEnvironmentVariables(item.Target.Trim().Trim('"'));
        if (item.Kind == "app" && Path.GetFileName(text) == text && text.Length > 0)
        {
            var name = Path.HasExtension(text) ? text : text + ".exe";
            foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).Prepend(Environment.SystemDirectory))
                if (Path.IsPathFullyQualified(folder) && File.Exists(Path.Combine(folder, name))) return Path.Combine(folder, name);
            throw new DeskException("error.programMissing", ("path", item.Target));
        }
        var path = Files.Full(text);
        if (item.Kind == "folder" ? !Directory.Exists(path) : !File.Exists(path))
            throw new DeskException(item.Kind switch { "folder" => "error.folderMissing", "app" => "error.programMissing", _ => "error.fileMissing" }, ("path", path));
        return path;
    }

    public static string CheckUrl(string text) =>
        Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.Host.Length > 0 ? uri.AbsoluteUri : throw new DeskException("error.urlInvalid", ("value", text));

    private static bool IsRunning(string target)
    {
        var name = Path.GetFileNameWithoutExtension(target.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? ShellLink.Read(target).Target : target);
        if (name.Length == 0) return false;
        var found = Process.GetProcessesByName(name);
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }

    /// <summary>Programs of the Start menu, for picking one without searching the disk.</summary>
    public static List<StartMenuEntry> StartMenu(params string[] folders)
    {
        if (folders.Length == 0) folders = [Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), Environment.GetFolderPath(Environment.SpecialFolder.Programs)];
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        var list = new List<StartMenuEntry>();
        foreach (var file in folders.Where(Directory.Exists).SelectMany(f => Directory.EnumerateFiles(f, "*.lnk", options)))
        {
            var (target, arguments) = ShellLink.Read(file);
            // Some installers hide the program behind their own link type, and Script Host writes "?" for letters it
            // cannot represent; then the link itself is started.
            if (target.Length == 0 || target.Contains('?')) (target, arguments) = (file, "");
            else if (!target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(target)) continue;
            list.Add(new(Path.GetFileNameWithoutExtension(file), target, arguments));
        }
        return [.. list.DistinctBy(e => (e.Name.ToUpperInvariant(), e.Target.ToUpperInvariant())).OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)];
    }
}

/// <summary>Reads and writes .lnk files through the Windows Script Host object that ships with Windows.</summary>
public static class ShellLink
{
    private static dynamic Open(string file)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell") ?? throw new DeskException("error.linkUnavailable"))!;
        return shell.CreateShortcut(file);
    }

    public static (string Target, string Arguments) Read(string file)
    {
        try { var link = Open(file); return ((string)link.TargetPath, (string)link.Arguments); }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or IOException or DeskException) { return ("", ""); }
    }

    public static void Write(string file, string target, string arguments)
    {
        var link = Open(file);
        link.TargetPath = target;
        link.Arguments = arguments;
        link.WorkingDirectory = Path.GetDirectoryName(target);
        link.Save();
    }
}

/// <summary>Start with Windows: one shortcut in the Startup folder of the user, which can also be seen and removed there.</summary>
public sealed class Autostart(string folder, string program)
{
    private string File => Path.Combine(folder, "DeskOps.lnk");
    public bool Enabled => System.IO.File.Exists(File) && ShellLink.Read(File).Target.Equals(program, StringComparison.OrdinalIgnoreCase);
    public void Set(bool on)
    {
        if (on) ShellLink.Write(File, program, "--tray");
        else System.IO.File.Delete(File);
    }
}
