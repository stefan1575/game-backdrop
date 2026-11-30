using GameBackdrop.Core.Settings;

namespace GameBackdrop.Core.Tests;

/// <summary>The tray tooltip's count follows the list as games are added or removed, without a restart.</summary>
public sealed class TrayTextFollowsListTests : IDisposable
{
    private const string Dota = @"C:\Games\dota 2 beta\game\bin\win64\dota2.exe";
    private const string Novel = @"D:\VN\Novel\novel.exe";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "GameBackdropTests", Guid.NewGuid().ToString("N"));
    private readonly List<string> _shown = [];

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private GameListModel Open() => GameListModel.Load(new SettingsStore(Path.Combine(_folder, "settings.json")));

    [Fact]
    public void TheTooltipIsShownAtOnceWithTheListsCount()
    {
        var games = Open();

        TestCopy.FollowTrayText(games, null, elevated: false, _shown.Add);

        Assert.Equal(["Game Backdrop: no games"], _shown);
    }

    [Fact]
    public void AddingAndRemovingGamesRebuildsTheTooltipWithTheNewCount()
    {
        var games = Open();
        TestCopy.FollowTrayText(games, null, elevated: false, _shown.Add);

        _ = games.Add(Dota, "Dota 2");
        _ = games.Add(Novel, null);
        _ = games.Remove(Dota);

        Assert.Equal(
            ["Game Backdrop: no games", "Game Backdrop: 1 game", "Game Backdrop: 2 games", "Game Backdrop: 1 game"],
            _shown);
    }

    [Fact]
    public void AGameSwitchedOffStillCounts()
    {
        var games = Open();
        _ = games.Add(Dota, "Dota 2");
        TestCopy.FollowTrayText(games, null, elevated: false, _shown.Add);

        _ = games.SetEnabled(Dota, enabled: false);

        Assert.Equal("Game Backdrop: 1 game", _shown[^1]);
    }

    [Fact]
    public void ATestCopysTooltipKeepsSayingSoAsItsCountChanges()
    {
        var games = Open();
        var copy = TestCopy.For(Path.Combine(_folder, "settings.json")) ?? throw new InvalidOperationException("No test copy.");
        TestCopy.FollowTrayText(games, copy, elevated: true, _shown.Add);

        _ = games.Add(Dota, "Dota 2");

        Assert.Equal(TestCopy.TrayText(copy, elevated: true, 1), _shown[^1]);
        Assert.StartsWith("TEST COPY of Game Backdrop (administrator): 1 game\n", _shown[^1], StringComparison.Ordinal);
    }
}
