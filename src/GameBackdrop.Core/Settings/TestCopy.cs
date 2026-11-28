namespace GameBackdrop.Core.Settings;

/// <summary>
/// A copy started with its own <c>--settings</c> file is a test copy (the safe run's): it runs
/// beside the real copy, so it must look different in the tray, and the windows it offers to add
/// come only from its scratch folder, so neither the screen nor a picture of it shows a real
/// window's title or path. The real copy (no <c>--settings</c>) is unchanged.
/// </summary>
public static class TestCopy
{
    /// <summary>The most a tray icon's tooltip holds (NotifyIcon.Text).</summary>
    public const int TrayTextLimit = 127;

    /// <summary>
    /// Whether the open-window picker offers this program: any for the real copy; for a test
    /// copy, only one whose exe is under the folder that holds its settings file.
    /// </summary>
    public static bool Offers(string? customSettings, string exePath)
    {
        if (customSettings is null) return true;
        if (string.IsNullOrWhiteSpace(exePath)) return false;
        var folder = Path.GetDirectoryName(Path.GetFullPath(customSettings));
        if (string.IsNullOrEmpty(folder)) return false;
        var prefix = Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(exePath).StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The tray icon's tooltip: a test copy's starts with TEST COPY and names its settings folder.</summary>
    public static string TrayText(string? customSettings, bool elevated)
    {
        var admin = elevated ? " (administrator)" : "";
        if (customSettings is null) return "Game Backdrop" + admin;
        var head = $"TEST COPY of Game Backdrop{admin}, settings in ";
        var folder = Path.GetDirectoryName(Path.GetFullPath(customSettings)) ?? customSettings;
        var room = TrayTextLimit - head.Length;
        // The end of the folder says most: keep it, and cut the start.
        return head + (folder.Length <= room ? folder : "…" + folder[^(room - 1)..]);
    }
}
