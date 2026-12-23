using System.Runtime.InteropServices;

namespace DeskOps.Core;

/// <summary>Path checks and single file operations. Nothing here ever replaces an existing file.</summary>
public static class Files
{
    /// <summary>A full path; environment variables such as %USERPROFILE% are filled in.</summary>
    public static string Full(string path)
    {
        path = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
        if (!Path.IsPathFullyQualified(path)) throw new DeskException("error.pathRelative", ("path", path));
        RefuseDevice(path);
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    public static bool Inside(string path, string folder) =>
        path.Equals(folder, StringComparison.OrdinalIgnoreCase) || path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>\\?\C:\..., \\.\C:\... and \\computer\C$ are other spellings of local folders that would slip past the checks below.</summary>
    private static void RefuseDevice(string path)
    {
        var p = path.Replace('/', '\\');
        if (p.StartsWith(@"\\?\", StringComparison.Ordinal) || p.StartsWith(@"\\.\", StringComparison.Ordinal)
            || (p.StartsWith(@"\\", StringComparison.Ordinal) && p.Split('\\', StringSplitOptions.RemoveEmptyEntries) is [_, var share, ..] && share.EndsWith('$')))
            throw new DeskException("error.pathProtected", ("path", path));
    }

    /// <summary>
    /// Refuses drive roots, Windows, program folders, application data and the profile folder itself. The place on disk
    /// counts as well as the spelling, so a junction, a substituted drive or a short 8.3 name does not open a way in.
    /// </summary>
    public static void RefuseProtected(string path)
    {
        RefuseDevice(path);
        if (Protected(path) || Protected(Real(path))) throw new DeskException("error.pathProtected", ("path", path));
    }

    private static readonly string Temp = Real(Path.TrimEndingDirectorySeparator(Path.GetTempPath()));

    private static bool Protected(string path)
    {
        static string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        string[] whole = [Folder(Environment.SpecialFolder.Windows), Folder(Environment.SpecialFolder.ProgramFiles), Folder(Environment.SpecialFolder.ProgramFilesX86),
            Folder(Environment.SpecialFolder.CommonApplicationData), Folder(Environment.SpecialFolder.ApplicationData), Folder(Environment.SpecialFolder.LocalApplicationData)];
        if (Path.GetPathRoot(path)!.TrimEnd('\\').Equals(path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return true;
        if (Inside(Folder(Environment.SpecialFolder.UserProfile), path) || whole.Any(w => w.Length > 0 && Inside(w, path))) return true;
        // Temporary files are part of application data, but tidying a folder there is harmless.
        var real = Real(path);
        return !(Inside(real, Temp) && !real.Equals(Temp, StringComparison.OrdinalIgnoreCase)) && whole.Any(w => w.Length > 0 && Inside(path, w));
    }

    /// <summary>The path with links, substituted drives and short names resolved, as far as it exists.</summary>
    internal static string Real(string path)
    {
        var rest = "";
        for (var part = path; !string.IsNullOrEmpty(part); part = Path.GetDirectoryName(part))
        {
            using var handle = CreateFile(part, 0, 7 /* share everything */, 0, 3 /* existing */, 0x02000000 /* also folders */, 0);
            if (!handle.IsInvalid)
            {
                var text = new System.Text.StringBuilder(1024);
                var length = GetFinalPathNameByHandle(handle, text, text.Capacity, 0);
                if (length > 0 && length < text.Capacity)
                {
                    var real = text.ToString();
                    real = real.StartsWith(@"\\?\UNC\", StringComparison.Ordinal) ? @"\\" + real[8..] : real.StartsWith(@"\\?\", StringComparison.Ordinal) ? real[4..] : real;
                    return Path.TrimEndingDirectorySeparator(Path.Combine(real, rest));
                }
            }
            rest = Path.Combine(Path.GetFileName(part), rest);
        }
        return path;
    }

    public static string Free(string target, HashSet<string>? taken = null)
    {
        bool Used(string p) => Path.Exists(p) || taken?.Contains(p) == true;
        if (!Used(target)) return target;
        var stem = Path.Combine(Path.GetDirectoryName(target)!, Path.GetFileNameWithoutExtension(target));
        for (var i = 2; i < 10_000; i++)
            if (!Used($"{stem} ({i}){Path.GetExtension(target)}")) return $"{stem} ({i}){Path.GetExtension(target)}";
        throw new DeskException("error.targetExists", ("path", target));
    }

    public static void Move(string from, string to)
    {
        if (Path.GetPathRoot(from)!.Equals(Path.GetPathRoot(to), StringComparison.OrdinalIgnoreCase)) { File.Move(from, to, false); return; }
        // Another drive: the original goes away only after the copy is complete under its final name.
        Copy(from, to);
        File.Delete(from);
    }

    /// <summary>Copies next to the target first, so a stopped copy never leaves half a file under the final name.</summary>
    public static void Copy(string from, string to)
    {
        var part = $"{to}.{Ids.New()}.part";
        try
        {
            File.Copy(from, part, false);
            File.Move(part, to, false);
        }
        catch { File.Delete(part); throw; }
    }

    public static void Recycle(string path)
    {
        // Network and most removable drives have no Recycle Bin; Windows would delete for good.
        var root = Path.GetPathRoot(path)!;
        if (root.StartsWith(@"\\", StringComparison.Ordinal) || new DriveInfo(root).DriveType != DriveType.Fixed) throw new DeskException("error.noRecycleBin", ("path", path));
        // ALLOWUNDO | NOCONFIRMATION | SILENT | NOERRORUI | WANTNUKEWARNING
        var op = new SHFILEOPSTRUCT { wFunc = 3, pFrom = path + "\0\0", fFlags = 0x40 | 0x10 | 0x4 | 0x400 | 0x4000 };
        var code = SHFileOperation(ref op);
        if (code != 0 || op.fAnyOperationsAborted || File.Exists(path)) throw new DeskException("error.recycleFailed", ("path", path), ("code", $"{code}"));
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public nint hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public nint hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string path, uint access, uint share, nint security, uint mode, uint flags, nint template);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int GetFinalPathNameByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle handle, System.Text.StringBuilder path, int size, uint flags);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHFileOperation(ref SHFILEOPSTRUCT op);
}
