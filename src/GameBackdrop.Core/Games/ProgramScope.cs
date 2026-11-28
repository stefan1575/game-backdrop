namespace GameBackdrop.Core.Games;

/// <summary>
/// Which programs a copy of the app may act on and show: any (the real copy), or only those whose
/// exe is inside one folder (a test copy's settings folder). <see cref="GameList"/> asks it before
/// it matches a window to a game, so a window outside it is never restyled, moved, ordered or
/// backdropped, whatever is on the list; the list window and the open-window picker ask it before
/// they show a program.
/// </summary>
public sealed class ProgramScope
{
    /// <summary>What a list row says in place of the path of a program outside a test copy's folder.</summary>
    public const string OutsideRowText = "outside the test folder";

    /// <summary>Why a program outside a test copy's folder wasn't added. It doesn't name the program.</summary>
    public const string RefusedMessage =
        "That program is outside the test folder, so it wasn't added. A test copy only takes programs inside the folder that holds its settings file.";

    /// <summary>What the open-window picker says when it has nothing to offer a test copy.</summary>
    public const string NothingOpenMessage =
        "No windows of programs inside the test folder are open that aren't on the list already.\nStart one, then press Refresh.";

    /// <summary>What a test copy's Browse says when its folder holds no programs.</summary>
    public const string NoProgramsMessage = "There are no programs in the test folder.";

    // The folder's full path, ending with a separator, so a sibling whose name starts the same is outside.
    private readonly string? _prefix;

    private ProgramScope(string? folder)
    {
        Folder = folder;
        _prefix = folder is null ? null : Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar;
    }

    /// <summary>Every program: the real copy's scope.</summary>
    public static ProgramScope Any { get; } = new(null);

    /// <summary>Only programs inside <paramref name="folder"/>, a full path.</summary>
    public static ProgramScope Inside(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        if (!Path.IsPathFullyQualified(folder)) throw new ArgumentException("Not a full path.", nameof(folder));
        return new(Path.GetFullPath(folder));
    }

    /// <summary>The folder programs must be inside, or null for <see cref="Any"/>.</summary>
    public string? Folder { get; }

    /// <summary>
    /// Whether the program at <paramref name="exePath"/> is in scope. Inside a folder: a full path
    /// (a relative one is refused, not resolved against the current folder) that, with <c>.</c> and
    /// <c>..</c> resolved and compared case-insensitively, lies below the folder. A path that can't
    /// be read as one is out.
    /// </summary>
    public bool Allows(string? exePath)
    {
        if (_prefix is null) return true;
        if (string.IsNullOrWhiteSpace(exePath)) return false;
        var path = exePath.Trim().Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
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
        return full.Length > _prefix.Length && full.StartsWith(_prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The programs (<c>*.exe</c>) inside <see cref="Folder"/> and its subfolders, as a test copy's
    /// Browse offers them; none for <see cref="Any"/> or a missing folder. Links and junctions
    /// aren't followed, and every path is checked with <see cref="Allows"/>.
    /// </summary>
    public IReadOnlyList<string> ProgramsInFolder()
    {
        if (Folder is null || !Directory.Exists(Folder)) return [];
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };
        return [.. Directory.EnumerateFiles(Folder, "*.exe", options).Where(Allows)
            .Order(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>How a test copy's Browse names a program: its path inside <see cref="Folder"/> (the full path for <see cref="Any"/>).</summary>
    public string ShownPath(string exePath) =>
        Folder is null ? exePath : Path.GetRelativePath(Folder, exePath);
}
