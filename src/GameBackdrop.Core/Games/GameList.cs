using GameBackdrop.Core.Settings;

namespace GameBackdrop.Core.Games;

/// <summary>
/// The games the controller acts on, matched by full exe path, case-insensitively. Every window
/// the controller acts on is matched here first, so <paramref name="scope"/> holds for all of
/// them: a game outside it never matches, whatever put it on the list.
/// </summary>
/// <param name="scope">The programs this copy may act on; <see cref="ProgramScope.Any"/> if null.</param>
public sealed class GameList(IEnumerable<GameEntry> games, ProgramScope? scope = null)
{
    // An entry without a path can never match; dropping it keeps matching safe whoever built the list.
    private readonly IReadOnlyList<GameEntry> _games = games.Where(g => !string.IsNullOrWhiteSpace(g?.ExePath)).ToList();
    private readonly ProgramScope _scope = scope ?? ProgramScope.Any;

    public static GameList Empty { get; } = new([]);

    /// <summary>The enabled game whose exe is <paramref name="exePath"/>, or null; null too for an exe outside the scope.</summary>
    public GameEntry? FindEnabled(string? exePath)
    {
        if (!_scope.Allows(exePath)) return null;
        return _games.FirstOrDefault(g => g.Enabled && g.IsFor(exePath));
    }
}
