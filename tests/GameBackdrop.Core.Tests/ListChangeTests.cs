using GameBackdrop.Core.Controller;
using GameBackdrop.Core.Games;
using GameBackdrop.Core.Geometry;
using GameBackdrop.Core.Settings;
using GameBackdrop.Core.WindowSystem;

namespace GameBackdrop.Core.Tests;

/// <summary>The running controller picking up changes made in the game list window.</summary>
public sealed class ListChangeTests
{
    private const string Dota = @"C:\Games\dota 2 beta\game\bin\win64\dota2.exe";
    private const string Novel = @"D:\VN\Novel\novel.exe";

    private static readonly MonitorInfo Primary = FakeWindowSystem.Primary;
    private static readonly WindowFrame DotaOriginal =
        new(FakeWindowSystem.Captioned, Rect.FromPosition(50, 60, new Size(816, 639)));

    private readonly FakeWindowSystem _desktop = new();
    private BackdropController? _controller;

    private BackdropController Controller =>
        _controller ?? throw new InvalidOperationException("StartController makes the controller.");

    private static GameEntry Entry(string exe, string name, bool enabled = true) =>
        new() { ExePath = exe, DisplayName = name, Enabled = enabled };

    private void StartController(params GameEntry[] games)
    {
        _controller = new BackdropController(_desktop, new GameList(games));
        _controller.Start();
    }

    private void ListChangesTo(params GameEntry[] games) => Controller.UpdateGames(new GameList(games));

    private FakeWindow OpenDota() => _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600), left: 50, top: 60);

    private void AssertPutBack(FakeWindow game, WindowFrame original)
    {
        Assert.Equal(original.Style, game.Style);
        Assert.Equal(original.Outer, game.Outer);
        Assert.False(game.IsMarkedFullscreen);
        Assert.All(_desktop.Backdrops.Values, b => Assert.True(b.IsDestroyed));
    }

    [Fact]
    public void SwitchingOffABackdroppedGamePutsItBackAndRemovesItsBackdrop()
    {
        StartController(Entry(Dota, "Dota 2"));
        var game = OpenDota();
        Assert.False(game.HasBorder);

        ListChangesTo(Entry(Dota, "Dota 2", enabled: false));

        AssertPutBack(game, DotaOriginal);
        Assert.Empty(Controller.TrackedWindows);
    }

    [Fact]
    public void RemovingABackdroppedGamePutsItBackAndRemovesItsBackdrop()
    {
        StartController(Entry(Dota, "Dota 2"), Entry(Novel, "Novel"));
        var game = OpenDota();

        ListChangesTo(Entry(Novel, "Novel"));

        AssertPutBack(game, DotaOriginal);
        Assert.False(_desktop.TaskbarCovered(Primary));
    }

    [Fact]
    public void KeepMouseInsideSwitchedOffFreesTheMouseAtOnceAndSwitchedOnKeepsItInsideAgain()
    {
        StartController(Entry(Dota, "Dota 2"));
        var game = OpenDota();
        Assert.Equal(game.Client, _desktop.CursorClip);

        ListChangesTo(new GameEntry { ExePath = Dota, DisplayName = "Dota 2", KeepMouseInside = false });
        Assert.Null(_desktop.CursorClip);
        Assert.False(game.HasBorder);

        ListChangesTo(Entry(Dota, "Dota 2"));
        Assert.Equal(game.Client, _desktop.CursorClip);
    }

    [Fact]
    public void SwitchingOffAGameInFrontFreesTheMouse()
    {
        StartController(Entry(Dota, "Dota 2"));
        OpenDota();

        ListChangesTo(Entry(Dota, "Dota 2", enabled: false));

        Assert.Null(_desktop.CursorClip);
    }

    [Fact]
    public void SwitchingOffOneGameLeavesAnotherGamesBackdropAlone()
    {
        StartController(Entry(Dota, "Dota 2"), Entry(Novel, "Novel"));
        var dota = OpenDota();
        var novel = _desktop.OpenWindowed(_desktop.StartProcess(Novel), new Size(1280, 720), left: 2000, top: 10);

        ListChangesTo(Entry(Dota, "Dota 2", enabled: false), Entry(Novel, "Novel"));

        Assert.True(dota.HasBorder);
        Assert.False(novel.HasBorder);
        var backdrop = Assert.Single(_desktop.VisibleBackdropsOn(FakeWindowSystem.Secondary));
        Assert.Same(backdrop, _desktop.DirectlyBehind(novel));
    }

    [Fact]
    public void ASwitchedOffGameShownAgainIsLeftAlone()
    {
        StartController(Entry(Dota, "Dota 2"));
        var game = OpenDota();
        ListChangesTo(Entry(Dota, "Dota 2", enabled: false));

        _desktop.Minimise(game);
        _desktop.Restore(game);
        _desktop.Hide(game);
        _desktop.Show(game);

        Assert.True(game.HasBorder);
        Assert.Empty(_desktop.VisibleBackdropsOn(Primary));
    }

    [Fact]
    public void AGameSwitchedBackOnWhileItRunsGetsItsBackdropWithoutARestart()
    {
        StartController(Entry(Dota, "Dota 2"));
        var game = OpenDota();
        ListChangesTo(Entry(Dota, "Dota 2", enabled: false));

        ListChangesTo(Entry(Dota, "Dota 2"));

        Assert.False(game.HasBorder);
        Assert.Same(Assert.Single(_desktop.VisibleBackdropsOn(Primary)), _desktop.DirectlyBehind(game));
    }

    /// <summary>A Dota process with a frameless splash in front (listed first) and its captioned main window.</summary>
    private (FakeWindow Splash, FakeWindow Main) OpenDotaWithSplash()
    {
        var process = _desktop.StartProcess(Dota);
        var splash = _desktop.OpenPopup(process, new Rect(100, 100, 500, 400));
        var main = _desktop.OpenWindowed(process, new Size(800, 600), left: 50, top: 60);
        return (splash, main);
    }

    private void AssertMainWindowChosen(FakeWindow splash, FakeWindow main)
    {
        Assert.Equal(main.Handle, Assert.Single(Controller.TrackedWindows).Window);
        Assert.False(main.HasBorder);
        Assert.Same(Assert.Single(_desktop.VisibleBackdropsOn(Primary)), _desktop.DirectlyBehind(main));
        Assert.Equal(new WindowFrame(FakeWindowSystem.Popup, new Rect(100, 100, 500, 400)), new WindowFrame(splash.Style, splash.Outer));
    }

    [Fact]
    public void AGameAddedWhileRunningGetsItsMainWindowChosenAsAtStart()
    {
        StartController();
        var (splash, main) = OpenDotaWithSplash();

        ListChangesTo(Entry(Dota, "Dota 2"));

        AssertMainWindowChosen(splash, main);
    }

    [Fact]
    public void AGameSwitchedBackOnGetsItsMainWindowChosenAsAtStart()
    {
        StartController(Entry(Dota, "Dota 2", enabled: false));
        var (splash, main) = OpenDotaWithSplash();

        ListChangesTo(Entry(Dota, "Dota 2"));

        AssertMainWindowChosen(splash, main);
    }

    [Fact]
    public void AGameKeptOnThroughAChangeKeepsItsWindowOverAnotherItHasOpen()
    {
        StartController(Entry(Dota, "Dota 2"));
        var game = OpenDota();
        // A second, larger captioned window the controller never saw shown (a missed event).
        var other = _desktop.OpenWindowed(game.Process, new Size(1024, 768), left: 300, top: 200, show: false);
        other.IsVisible = true;

        ListChangesTo(Entry(Dota, "Dota 2 Reborn"));

        Assert.Equal(game.Handle, Assert.Single(Controller.TrackedWindows).Window);
        Assert.False(game.HasBorder);
        Assert.True(other.HasBorder);
    }

    [Fact]
    public void ARunningGameAddedToTheListGetsItsBackdropAtOnce()
    {
        StartController();
        var game = OpenDota();
        Assert.True(game.HasBorder);

        ListChangesTo(Entry(Dota, "Dota 2"));

        Assert.False(game.HasBorder);
        Assert.Single(_desktop.VisibleBackdropsOn(Primary));
    }

    [Fact]
    public void AListChangeThatKeepsAGameOnLeavesItsBackdropAsItIsAndTakesItsNewName()
    {
        StartController(Entry(Dota, "dota2"));
        var game = OpenDota();
        var backdrop = Assert.Single(_desktop.Backdrops.Values);
        var changesBefore = game.PortChanges.Count;

        ListChangesTo(Entry(Dota, "Dota 2"), Entry(Novel, "Novel"));

        Assert.False(game.HasBorder);
        Assert.False(backdrop.IsDestroyed);
        Assert.Equal(changesBefore, game.PortChanges.Count);
        Assert.Equal("Dota 2", Assert.Single(Controller.TrackedWindows).Game.DisplayName);
    }

    [Fact]
    public void ASwitchedOffGameThatCannotBePutBackYetIsPutBackOnQuit()
    {
        StartController(Entry(Dota, "Dota 2"));
        var game = OpenDota();
        game.FailNextChanges(ChangeResult.Failed);

        ListChangesTo(Entry(Dota, "Dota 2", enabled: false));

        Assert.False(game.HasBorder);
        Assert.Empty(_desktop.VisibleBackdropsOn(Primary));
        Assert.Empty(Controller.Stop());
        AssertPutBack(game, DotaOriginal);
    }

    [Fact]
    public void ASwitchedOffGameThatCouldNotBePutBackIsRetriedWhenItIsSwitchedOnAgain()
    {
        StartController(Entry(Dota, "Dota 2"));
        var game = OpenDota();
        game.FailNextChanges(ChangeResult.Failed);
        ListChangesTo(Entry(Dota, "Dota 2", enabled: false));

        ListChangesTo(Entry(Dota, "Dota 2"));

        Assert.False(game.HasBorder);
        Assert.Same(Assert.Single(_desktop.VisibleBackdropsOn(Primary)), _desktop.DirectlyBehind(game));
        Controller.Stop();
        AssertPutBack(game, DotaOriginal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGameThatCannotBePutBackOnTwoListChangesStillGetsItsOriginalFrameOnQuit(bool removed)
    {
        StartController(Entry(Dota, "Dota 2"), Entry(Novel, "Novel"));
        var game = OpenDota();
        game.FailNextChanges(ChangeResult.Failed);
        GameEntry[] withoutDota = removed ? [Entry(Novel, "Novel")] : [Entry(Dota, "Dota 2", enabled: false), Entry(Novel, "Novel")];
        ListChangesTo(withoutDota);

        // The retry on the next change fails too: the frame is still owed.
        game.FailNextChanges(ChangeResult.Failed);
        ListChangesTo([.. withoutDota, Entry(@"C:\Games\other.exe", "Other")]);

        Assert.Empty(Controller.Stop());
        AssertPutBack(game, DotaOriginal);
    }

    [Fact]
    public void AReplacedSplashThatCannotBePutBackOnAListChangeEitherStillGetsItsOriginalFrameOnQuit()
    {
        StartController(Entry(Novel, "Novel"));
        var process = _desktop.StartProcess(Novel);
        var splashOriginal = new WindowFrame(FakeWindowSystem.Captioned, new Rect(100, 100, 500, 400));
        var splash = _desktop.Open(process, splashOriginal.Style, splashOriginal.Outer);
        splash.FailNextChanges(ChangeResult.Failed);
        _desktop.OpenWindowed(process, new Size(1280, 720));
        Assert.False(splash.HasBorder);

        splash.FailNextChanges(ChangeResult.Failed);
        ListChangesTo();

        Assert.False(splash.HasBorder);
        Assert.Empty(Controller.Stop());
        AssertPutBack(splash, splashOriginal);
    }

    [Fact]
    public void SwitchingOffAFullscreenGameChangesNothingOnIt()
    {
        StartController(Entry(Dota, "Dota 2"));
        var game = _desktop.OpenPopup(_desktop.StartProcess(Dota), Primary.Bounds);

        ListChangesTo(Entry(Dota, "Dota 2", enabled: false));

        Assert.Empty(game.PortChanges);
        Assert.Empty(Controller.TrackedWindows);
    }

    [Fact]
    public void SwitchingOffAGameWhoseWindowHasClosedLeavesAloneTheWindowThatNowHasItsHandle()
    {
        StartController(Entry(Dota, "Dota 2"));
        var game = OpenDota();
        var other = _desktop.ReplaceUnderItsHandle(game, _desktop.StartProcess(@"C:\Apps\other.exe"),
            FakeWindowSystem.Captioned, Rect.FromPosition(10, 10, new Size(400, 300)));

        ListChangesTo(Entry(Dota, "Dota 2", enabled: false));

        Assert.Empty(other.PortChanges);
        Assert.Equal(Rect.FromPosition(10, 10, new Size(400, 300)), other.Outer);
    }

    [Fact]
    public void AListChangeAfterQuittingBackdropsNothing()
    {
        StartController();
        var game = OpenDota();
        Controller.Stop();

        ListChangesTo(Entry(Dota, "Dota 2"));

        Assert.True(game.HasBorder);
        Assert.Empty(_desktop.Backdrops);
    }
}
