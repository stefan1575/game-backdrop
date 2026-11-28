namespace GameBackdrop.Core.Settings;

/// <summary>
/// A copy started with its own <c>--settings</c> file: a test copy. It runs beside the real copy
/// (single-instance names of its own) and says it is a test copy wherever the real copy's tray
/// icon, tooltip and menu would show. The real copy (no <c>--settings</c>) has none of this:
/// <see cref="For"/> gives null for it.
/// </summary>
public sealed class TestCopy
{
    /// <summary>The most a tray icon's tooltip holds (NotifyIcon.Text).</summary>
    public const int TrayTextLimit = 127;

    private TestCopy(string settingsFile)
    {
        SettingsFile = Path.GetFullPath(settingsFile);
        Folder = Path.GetDirectoryName(SettingsFile) ?? throw new ArgumentException("A settings file needs a folder.", nameof(settingsFile));
    }

    /// <summary>The test copy of a <c>--settings</c> file, or null for the real copy.</summary>
    public static TestCopy? For(string? customSettings) => customSettings is null ? null : new(customSettings);

    public string SettingsFile { get; }

    /// <summary>The folder that holds <see cref="SettingsFile"/>, which names the test copy.</summary>
    public string Folder { get; }

    /// <summary>The disabled first item of its tray menu.</summary>
    public string MenuLabel => $"TEST COPY: {Folder}";

    /// <summary>
    /// The tray icon's tooltip. The real copy's is as it always was; a test copy's starts with
    /// TEST COPY and names its folder, cut at the start to fit <see cref="TrayTextLimit"/>.
    /// </summary>
    public static string TrayText(TestCopy? copy, bool elevated)
    {
        var admin = elevated ? " (administrator)" : "";
        if (copy is null) return "Game Backdrop" + admin;
        var head = $"TEST COPY of Game Backdrop{admin}: ";
        var room = TrayTextLimit - head.Length;
        // The end of the folder says most: keep it, and cut the start.
        return head + (copy.Folder.Length <= room ? copy.Folder : "…" + copy.Folder[^(room - 1)..]);
    }
}
