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
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    public static bool Inside(string path, string folder) =>
        path.Equals(folder, StringComparison.OrdinalIgnoreCase) || path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>Refuses drive roots, Windows, program folders, application data and the profile folder itself.</summary>
    public static void RefuseProtected(string path)
    {
        static string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        string[] whole = [Folder(Environment.SpecialFolder.Windows), Folder(Environment.SpecialFolder.ProgramFiles), Folder(Environment.SpecialFolder.ProgramFilesX86),
            Folder(Environment.SpecialFolder.CommonApplicationData), Folder(Environment.SpecialFolder.ApplicationData), Folder(Environment.SpecialFolder.LocalApplicationData)];
        var temp = Path.TrimEndingDirectorySeparator(Path.GetTempPath());
        var root = Path.GetPathRoot(path)!.TrimEnd('\\').Equals(path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        var inTemp = Inside(path, temp) && !path.Equals(temp, StringComparison.OrdinalIgnoreCase);
        if (root || (!inTemp && whole.Any(w => w.Length > 0 && Inside(path, w))) || Inside(Folder(Environment.SpecialFolder.UserProfile), path) || whole.Any(w => w.Length > 0 && Inside(w, path)))
            throw new DeskException("error.pathProtected", ("path", path));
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
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHFileOperation(ref SHFILEOPSTRUCT op);
}
