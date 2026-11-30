using GameBackdrop.Core.Games;

namespace GameBackdrop.Core.Settings;

/// <summary>
/// A copy started with its own <c>--settings</c> file: a test copy. It runs beside the real copy
/// (single-instance names of its own) and says it is a test copy wherever the real copy's tray
/// icon, tooltip and menu would show. It acts on and shows only programs inside its folder
/// (<see cref="Scope"/>). The real copy (no <c>--settings</c>) has none of this:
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

    /// <summary>The programs it may act on and show: those inside <see cref="Folder"/>.</summary>
    public ProgramScope Scope => ProgramScope.Inside(Folder);

    /// <summary>The scope of <paramref name="copy"/>: every program for the real copy (null).</summary>
    public static ProgramScope ScopeOf(TestCopy? copy) => copy?.Scope ?? ProgramScope.Any;

    /// <summary>The disabled first item of its tray menu.</summary>
    public string MenuLabel => $"TEST COPY: {Folder}";

    /// <summary>
    /// The tray icon's tooltip: the app's name and how many <paramref name="games"/> are on the
    /// list, enabled or not. A test copy's starts with TEST COPY and names its folder on a second
    /// line, cut at the start to fit <see cref="TrayTextLimit"/>; the count is never cut.
    /// </summary>
    public static string TrayText(TestCopy? copy, bool elevated, int games)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(games);
        var admin = elevated ? " (administrator)" : "";
        var count = games switch
        {
            0 => "no games",
            1 => "1 game",
            _ => $"{games} games",
        };
        if (copy is null) return $"Game Backdrop{admin}: {count}";
        var head = $"TEST COPY of Game Backdrop{admin}: {count}\n";
        var room = TrayTextLimit - head.Length;
        // The end of the folder says most: keep it, and cut the start.
        return head + (copy.Folder.Length <= room ? copy.Folder : "…" + copy.Folder[^(room - 1)..]);
    }

    /// <summary>
    /// Show the tray tooltip for <paramref name="games"/> now with <paramref name="show"/>, and
    /// again each time the list changes (<see cref="GameListModel.Changed"/>), so its count
    /// follows games added or removed without a restart.
    /// </summary>
    public static void FollowTrayText(GameListModel games, TestCopy? copy, bool elevated, Action<string> show)
    {
        ArgumentNullException.ThrowIfNull(games);
        ArgumentNullException.ThrowIfNull(show);
        show(TrayText(copy, elevated, games.Games.Count));
        games.Changed += () => show(TrayText(copy, elevated, games.Games.Count));
    }
}
