namespace Blitz3DCS.Runtime;

/// <summary>Opt-in filesystem operations implementing the documented legacy contract.</summary>
public static class LegacyFiles
{
    /// <summary>Returns the low signed 32 bits of file length, or zero for a directory/missing path.</summary>
    public static int FileSize(string file)
    {
        try
        {
            var path = Resolve(file, allowWildcard: true);
            return path is null || (File.GetAttributes(path) & FileAttributes.Directory) != 0
                ? 0 : unchecked((int)new FileInfo(path).Length);
        }
        catch (Exception error) when (IsPathFailure(error)) { return 0; }
    }

    /// <summary>Returns 1 for a file, 2 for a directory and 0 when unavailable.</summary>
    public static int FileType(string file)
    {
        try
        {
            var path = Resolve(file, allowWildcard: false);
            return path is null ? 0 : (File.GetAttributes(path) & FileAttributes.Directory) != 0 ? 2 : 1;
        }
        catch (Exception error) when (IsPathFailure(error)) { return 0; }
    }

    /// <summary>Returns the host working directory with legacy separators and a trailing backslash.</summary>
    public static string CurrentDir() => Path.TrimEndingDirectorySeparator(Directory.GetCurrentDirectory())
        .Replace('/', '\\').TrimEnd('\\') + "\\";

    /// <summary>Changes the host working directory when the path resolves to an existing directory.</summary>
    public static void ChangeDir(string dir)
    {
        try
        {
            var resolved = Resolve(dir, allowWildcard: false);
            if (resolved is not null && Directory.Exists(resolved))
                Directory.SetCurrentDirectory(resolved);
        }
        catch (Exception error) when (IsPathFailure(error)) { }
    }

    /// <summary>Copies an existing file to the destination path, overwriting an existing destination file.</summary>
    public static void CopyFile(string file, string to)
    {
        try
        {
            var source = Resolve(file, allowWildcard: false);
            if (source is null || !File.Exists(source)) return;
            var destination = ResolveOutput(to);
            if (destination is null || Directory.Exists(destination)) return;
            var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            if (string.Equals(source, destination, comparison)) return;
            File.Copy(source, destination, overwrite: true);
        }
        catch (Exception error) when (IsPathFailure(error)) { }
    }

    private static bool IsPathFailure(Exception error) => error is IOException
        or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    public static string AssetPath(string file)
    {
        var path = file.Replace('\\', Path.DirectorySeparatorChar);
        if (!OperatingSystem.IsLinux() || File.Exists(path)) return path;
        try { return Resolve(path, false) ?? path; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return path; }
    }

    internal static string? Resolve(string file, bool allowWildcard)
    {
        if (string.IsNullOrEmpty(file)) return null;
        var zero = file.IndexOf('\0');
        if (zero >= 0) file = file[..zero]; // Win32 receives the original BBStr through c_str().
        if (file.Length == 0) return null;
        var directoryRequired = file.EndsWith('\\') || file.EndsWith('/');
        var full = Path.GetFullPath(file.Replace('\\', Path.DirectorySeparatorChar));
        var root = Path.GetPathRoot(full)!;
        var parts = full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        var current = root;
        for (var index = 0; index < parts.Length; index++)
        {
            var part = parts[index];
            if (part.IndexOfAny(['*', '?']) >= 0)
            {
                if (!allowWildcard || index != parts.Length - 1) return null;
                // FindFirstFile historically observes filesystem enumeration order, not sorted order.
                var match = Directory.EnumerateFileSystemEntries(current, part, new EnumerationOptions {
                    MatchType = System.IO.MatchType.Win32, MatchCasing = MatchCasing.CaseInsensitive,
                    AttributesToSkip = 0, IgnoreInaccessible = false
                }).FirstOrDefault();
                return directoryRequired && !Directory.Exists(match) ? null : match;
            }
            var exact = Path.Combine(current, part);
            if (File.Exists(exact) || Directory.Exists(exact)) { current = exact; continue; }
            // A Windows legacy project may use different casing on a case-sensitive host.
            var matches = Directory.EnumerateFileSystemEntries(current)
                .Where(path => string.Equals(Path.GetFileName(path), part, StringComparison.OrdinalIgnoreCase))
                .Take(2).ToArray();
            if (matches.Length != 1) return null; // Ambiguous host spellings have no unique Windows equivalent.
            current = matches[0];
        }
        return directoryRequired && !Directory.Exists(current) ? null : current;
    }

    internal static string? ResolveOutput(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        var zero = path.IndexOf('\0');
        if (zero >= 0) path = path[..zero];
        if (path.Length == 0 || path.EndsWith('\\') || path.EndsWith('/')) return null;
        var existing = Resolve(path, allowWildcard: false);
        if (existing is not null) return existing;
        var full = Path.GetFullPath(path.Replace('\\', Path.DirectorySeparatorChar));
        var directory = Path.GetDirectoryName(full);
        if (string.IsNullOrEmpty(directory)) return null;
        var parent = Resolve(directory, allowWildcard: false);
        var name = Path.GetFileName(full);
        return parent is null || !Directory.Exists(parent) || string.IsNullOrEmpty(name)
            ? null : Path.Combine(parent, name);
    }
}
