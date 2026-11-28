namespace GameBackdrop.Core.Games;

/// <summary>
/// Which programs a copy of the app may act on: any (the real copy), or only those whose exe is
/// under one folder (a test copy's settings folder). <see cref="GameList"/> asks it before it
/// matches a window to a game, so a window outside the scope is never restyled, moved, ordered or
/// backdropped, however its exe got onto the list.
/// </summary>
public sealed class ProgramScope
{
    // The folder's full path, ending with a separator, so a sibling whose name starts the same is outside.
    private readonly string? _prefix;

    private ProgramScope(string? folder)
    {
        Folder = folder;
        _prefix = folder is null ? null : Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar;
    }

    /// <summary>Every program: the real copy's scope.</summary>
    public static ProgramScope Any { get; } = new(null);

    /// <summary>Only programs under <paramref name="folder"/>, a full path.</summary>
    public static ProgramScope Under(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        if (!Path.IsPathFullyQualified(folder)) throw new ArgumentException("Not a full path.", nameof(folder));
        return new(Path.GetFullPath(folder));
    }

    /// <summary>The folder programs must be under, or null for <see cref="Any"/>.</summary>
    public string? Folder { get; }

    /// <summary>
    /// Whether the program at <paramref name="exePath"/> is in scope. Under a folder: a full path
    /// (a relative one is refused, not resolved against the current folder) that, with <c>..</c>
    /// resolved and compared case-insensitively, lies below the folder, through no symbolic link
    /// or junction below the folder (one could lead anywhere). A path that can't be checked is out.
    /// </summary>
    public bool Allows(string? exePath)
    {
        if (_prefix is null) return true;
        if (string.IsNullOrWhiteSpace(exePath)) return false;
        var path = exePath.Trim().Replace('/', '\\');
        if (!Path.IsPathFullyQualified(path)) return false;
        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
        return full.StartsWith(_prefix, StringComparison.OrdinalIgnoreCase) && !PassesThroughLink(full, _prefix);
    }

    /// <summary>
    /// The programs (<c>*.exe</c>) under the scope's folder that it allows, for a chooser that
    /// offers nothing else; none for <see cref="Any"/>. Links and junctions aren't followed.
    /// </summary>
    public IReadOnlyList<string> ProgramsInFolder()
    {
        if (Folder is null || !Directory.Exists(Folder)) return [];
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System,
        };
        return [.. Directory.EnumerateFiles(Folder, "*.exe", options).Where(Allows).Order(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Whether the exe or a folder between it and the scope's folder is a link (a reparse point).</summary>
    private static bool PassesThroughLink(string full, string prefix)
    {
        for (var at = full; at.Length > prefix.Length; at = Path.GetDirectoryName(at) ?? "")
        {
            try
            {
                if (File.GetAttributes(at).HasFlag(FileAttributes.ReparsePoint)) return true;
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                // Not there (yet): nothing it could lead to.
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return true;
            }
        }
        return false;
    }
}
