using GameBackdrop.Core.Controller;
using GameBackdrop.Core.Games;
using GameBackdrop.Core.Geometry;
using GameBackdrop.Core.Settings;
using GameBackdrop.Core.WindowSystem;

namespace GameBackdrop.Core.Tests;

/// <summary>The hotkey's toggle: the backdrop off for the game in front (its window put back), and on again.</summary>
public sealed class ToggleTests
{
    private const string Dota = @"C:\Games\dota 2 beta\game\bin\win64\dota2.exe";
    private const string Novel = @"D:\VN\Novel\novel.exe";
    private const string Notepad = @"C:\Windows\System32\notepad.exe";

    private static readonly MonitorInfo Primary = FakeWindowSystem.Primary;

    private readonly FakeWindowSystem _desktop = new();
    private readonly List<GameEntry> _games =
    [
        new() { ExePath = Dota, DisplayName = "Dota 2" },
        new() { ExePath = Novel, DisplayName = "Novel" },
    ];

    private BackdropController StartController()
    {
        var controller = new BackdropController(_desktop, new GameList(_games));
        controller.Start();
        return controller;
    }

    private FakeWindow OpenGame(string exe = Dota, int left = 100, int top = 100) =>
        _desktop.OpenWindowed(_desktop.StartProcess(exe), new Size(800, 600), left, top);

    private FakeWindow OpenOtherApp() => _desktop.OpenWindowed(_desktop.StartProcess(Notepad), new Size(640, 480), 50, 50);

    /// <summary>The frame a game opened by <see cref="OpenGame"/> at 100,100 has before the app touches it.</summary>
    private static WindowFrame OpenedAt(int left, int top) =>
        new(FakeWindowSystem.Captioned, Rect.FromPosition(left, top, new Size(800 + 16, 600 + 39)));

    private static readonly Rect Centred = new(560, 240, 1360, 840);

    private void AssertBackdropOff(FakeWindow game, WindowFrame original)
    {
        Assert.Equal(original.Style, game.Style);
        Assert.Equal(original.Outer, game.Outer);
        Assert.Empty(_desktop.VisibleBackdropsOn(Primary));
        Assert.False(game.IsMarkedFullscreen);
        Assert.False(_desktop.TaskbarCovered(Primary));
    }

    private void AssertBackdropOn(FakeWindow game)
    {
        Assert.False(game.HasBorder);
        Assert.Equal(Centred, game.Outer);
        var backdrop = Assert.Single(_desktop.VisibleBackdropsOn(Primary));
        Assert.Equal(Primary.Bounds, backdrop.Bounds);
        Assert.Same(backdrop, _desktop.DirectlyBehind(game));
        Assert.True(game.IsMarkedFullscreen);
    }

    [Fact]
    public void TogglingOffPutsTheGameWindowBackAndHidesTheBlack()
    {
        var controller = StartController();
        var game = OpenGame();

        controller.ToggleBackdrop();

        AssertBackdropOff(game, OpenedAt(100, 100));
    }

    [Fact]
    public void TogglingOnAgainRestylesCentresAndBacksTheGameAgain()
    {
        var controller = StartController();
        var game = OpenGame();

        controller.ToggleBackdrop();
        controller.ToggleBackdrop();

        AssertBackdropOn(game);
        Assert.True(_desktop.TaskbarCovered(Primary));
    }

    [Fact]
    public void TogglingWithNoTrackedGameChangesNothing()
    {
        var controller = StartController();
        var other = OpenOtherApp();
        var callsBefore = _desktop.Calls.Count;

        controller.ToggleBackdrop();

        Assert.Empty(other.PortChanges);
        Assert.DoesNotContain(_desktop.Calls.Skip(callsBefore), c => c.Call is PortCall.SetFrame or PortCall.CreateBackdrop or PortCall.MarkFullscreen);
    }

    [Fact]
    public void TogglingAGameInItsOwnFullscreenModeChangesNothing()
    {
        var controller = StartController();
        var game = _desktop.OpenPopup(_desktop.StartProcess(Dota), Primary.Bounds);

        controller.ToggleBackdrop();

        Assert.Empty(game.PortChanges);
        Assert.Empty(_desktop.Backdrops);
    }

    [Fact]
    public void AGameToggledOffStaysOffThroughFocusMinimiseHideAndMoves()
    {
        var controller = StartController();
        var game = OpenGame();
        controller.ToggleBackdrop();

        var other = OpenOtherApp();
        _desktop.UserActivates(game);
        _desktop.Minimise(game);
        _desktop.Restore(game);
        _desktop.Hide(game);
        _desktop.Show(game);
        _desktop.Move(game, Rect.FromPosition(2000, 0, game.Outer.Size));
        _desktop.UserActivates(other);
        _desktop.UserActivates(game);

        Assert.True(game.Style.HasCaption);
        Assert.Equal(Rect.FromPosition(2000, 0, OpenedAt(0, 0).Outer.Size), game.Outer);
        Assert.DoesNotContain(_desktop.Backdrops.Values, b => b.IsVisible);
        Assert.False(game.IsMarkedFullscreen);
    }

    [Fact]
    public void AGameToggledOffGetsItsBackdropAgainWhenRelaunched()
    {
        var controller = StartController();
        var first = OpenGame();
        controller.ToggleBackdrop();

        _desktop.Close(first);
        var relaunched = OpenGame();

        AssertBackdropOn(relaunched);
    }

    [Fact]
    public void AGameToggledOffOnItsSplashStaysOffWhenItsMainWindowReplacesIt()
    {
        var controller = StartController();
        var process = _desktop.StartProcess(Dota);
        var splash = _desktop.OpenPopup(process, Rect.FromPosition(800, 400, new Size(320, 200)));
        Assert.Single(_desktop.VisibleBackdropsOn(Primary));
        controller.ToggleBackdrop();

        var main = _desktop.OpenWindowed(process, new Size(800, 600));

        Assert.True(main.Style.HasCaption);
        Assert.Empty(main.PortChanges);
        Assert.Empty(_desktop.VisibleBackdropsOn(Primary));

        controller.ToggleBackdrop();

        AssertBackdropOn(main);
    }

    [Fact]
    public void AGameToggledOffOnItsSplashStaysOffWhenTheSplashClosesBeforeItsMainWindowOpens()
    {
        var controller = StartController();
        var process = _desktop.StartProcess(Dota);
        var splash = _desktop.OpenPopup(process, Rect.FromPosition(800, 400, new Size(320, 200)));
        controller.ToggleBackdrop();

        _desktop.Close(splash);
        var main = _desktop.OpenWindowed(process, new Size(800, 600));

        Assert.True(main.Style.HasCaption);
        Assert.Empty(main.PortChanges);
        Assert.Empty(_desktop.VisibleBackdropsOn(Primary));

        controller.ToggleBackdrop();

        AssertBackdropOn(main);
    }

    [Fact]
    public void AGameToggledOffStaysOffWhenItClosesItsWindowAndOpensANewOne()
    {
        var controller = StartController();
        var process = _desktop.StartProcess(Dota);
        var first = _desktop.OpenWindowed(process, new Size(800, 600));
        controller.ToggleBackdrop();

        // A game that recreates its window (a renderer or resolution change) is still the same run.
        _desktop.Close(first);
        var second = _desktop.OpenWindowed(process, new Size(800, 600));

        Assert.Empty(second.PortChanges);
        Assert.Empty(_desktop.VisibleBackdropsOn(Primary));
    }

    [Fact]
    public void AGameToggledOffGetsItsBackdropAgainWhenRelaunchedUnderTheSameProcessId()
    {
        var controller = StartController();
        var first = OpenGame();
        controller.ToggleBackdrop();

        _desktop.Close(first);
        var relaunched = _desktop.OpenWindowed(_desktop.StartProcess(Dota, reusingIdOf: first.Process), new Size(800, 600));

        Assert.Equal(first.Process.Id, relaunched.Process.Id);
        AssertBackdropOn(relaunched);
    }

    [Fact]
    public void TheToggleActsOnTheGameInFrontNotOnAnotherRunningGame()
    {
        var controller = StartController();
        var dota = OpenGame(Dota);
        var novel = OpenGame(Novel, left: 2000, top: 0);

        controller.ToggleBackdrop();

        Assert.True(novel.Style.HasCaption);
        Assert.False(dota.HasBorder);
        Assert.True(dota.IsMarkedFullscreen);
    }

    [Fact]
    public void WithNoGameInFrontTheToggleActsOnTheGameMostRecentlyInFront()
    {
        var controller = StartController();
        var dota = OpenGame(Dota);
        var novel = OpenGame(Novel, left: 2000, top: 0);
        _desktop.UserActivates(dota);
        OpenOtherApp();

        controller.ToggleBackdrop();

        AssertBackdropOff(dota, OpenedAt(100, 100));
        Assert.False(novel.HasBorder);
    }

    [Fact]
    public void AGameAlreadyRunningAndInFrontWhenTheAppStartsCanBeToggled()
    {
        OpenGame(Novel, left: 2000, top: 0);
        var dota = OpenGame(Dota);
        var controller = StartController();

        controller.ToggleBackdrop();

        AssertBackdropOff(dota, OpenedAt(100, 100));
    }

    [Fact]
    public void TheGameInFrontWhenTheAppStartsIsToggledAfterTheUserSwitchesToAnotherApp()
    {
        var dota = OpenGame(Dota);
        var controller = StartController();
        OpenOtherApp();

        controller.ToggleBackdrop();

        AssertBackdropOff(dota, OpenedAt(100, 100));
    }

    [Fact]
    public void ClosingTheGameMostRecentlyInFrontHandsTheToggleToTheOneInFrontBeforeIt()
    {
        var controller = StartController();
        var dota = OpenGame(Dota);
        var novel = OpenGame(Novel, left: 2000, top: 0);
        _desktop.UserActivates(dota);
        _desktop.UserActivates(novel);
        OpenOtherApp();
        _desktop.Close(novel);

        controller.ToggleBackdrop();

        AssertBackdropOff(dota, OpenedAt(100, 100));
    }

    [Fact]
    public void AMainWindowThatReplacedTheSplashInFrontKeepsItsPlaceInTheToggleSHistory()
    {
        var controller = StartController();
        var process = _desktop.StartProcess(Dota);
        _desktop.OpenPopup(process, Rect.FromPosition(800, 400, new Size(320, 200)));
        // The main window comes up without taking the foreground, so it never gets a Foreground event.
        var main = _desktop.OpenWindowed(process, new Size(800, 600), show: false);
        _desktop.ShowWithoutActivating(main);
        AssertBackdropOn(main);
        OpenOtherApp();

        controller.ToggleBackdrop();

        AssertBackdropOff(main, OpenedAt(100, 100));
    }

    [Fact]
    public void TogglingOnTakesTheWindowAsTheUserLeftItAndQuittingPutsThatBack()
    {
        var controller = StartController();
        var game = OpenGame();
        controller.ToggleBackdrop();
        var moved = Rect.FromPosition(300, 200, game.Outer.Size);
        _desktop.Move(game, moved);

        controller.ToggleBackdrop();
        AssertBackdropOn(game);
        controller.Stop();

        AssertBackdropOff(game, new WindowFrame(FakeWindowSystem.Captioned, moved));
    }

    [Fact]
    public void QuittingWithTheGameToggledOffLeavesItAsItIs()
    {
        var controller = StartController();
        var game = OpenGame();
        controller.ToggleBackdrop();
        var changes = game.PortChanges.Count;

        Assert.Empty(controller.Stop());

        Assert.Equal(changes, game.PortChanges.Count);
        AssertBackdropOff(game, OpenedAt(100, 100));
    }

    [Fact]
    public void AToggleOffWhoseRestoreFailsKeepsTheBlackAndTheNextToggleTriesAgain()
    {
        var controller = StartController();
        var game = OpenGame();
        _desktop.FailNextChanges(game, ChangeResult.Failed);

        controller.ToggleBackdrop();
        Assert.False(game.HasBorder);
        Assert.Single(_desktop.VisibleBackdropsOn(Primary));

        controller.ToggleBackdrop();
        AssertBackdropOff(game, OpenedAt(100, 100));
    }

    // Review 3 F3: a toggle-off that puts the frame back but can't unmark leaves the record
    // restyled with its frame restored. Nothing may follow that window as a restyled game.
    [Fact]
    public void AToggleOffWhoseUnmarkFailsLeavesTheGameAloneWhenItMoves()
    {
        var controller = StartController();
        var game = OpenGame();
        _desktop.FailNextMarks(game);
        controller.ToggleBackdrop();

        _desktop.Move(game, Rect.FromPosition(200, 150, OpenedAt(100, 100).Outer.Size));

        Assert.True(game.HasBorder);
        Assert.Equal(Rect.FromPosition(200, 150, OpenedAt(100, 100).Outer.Size), game.Outer);
        Assert.Empty(_desktop.VisibleBackdropsOn(Primary));
    }

    [Fact]
    public void AToggleOffWhoseUnmarkFailsLeavesTheGameAloneOnTheRestoresOwnEvent()
    {
        var controller = StartController();
        var game = OpenGame();
        _desktop.FailNextMarks(game);
        controller.ToggleBackdrop();

        _desktop.Raise(WindowEventKind.LocationChanged, game);

        Assert.True(game.HasBorder);
        Assert.Equal(OpenedAt(100, 100).Outer, game.Outer);
        Assert.Empty(_desktop.VisibleBackdropsOn(Primary));
    }

    [Fact]
    public void AToggleOffWhoseUnmarkFailsLeavesTheGameAloneWhenItResizesOrGoesFullscreen()
    {
        var controller = StartController();
        var game = OpenGame();
        _desktop.FailNextMarks(game);
        controller.ToggleBackdrop();

        _desktop.ResizeClient(game, new Size(1024, 768));
        Assert.True(game.HasBorder);
        Assert.Empty(_desktop.VisibleBackdropsOn(Primary));

        _desktop.SetOwnFrame(game, FakeWindowSystem.Popup, Primary.Bounds);
        Assert.Equal(FakeWindowSystem.Popup, game.Style);
        Assert.Equal(Primary.Bounds, game.Outer);
        Assert.Empty(_desktop.VisibleBackdropsOn(Primary));
    }

    [Fact]
    public void AToggleOffWhoseUnmarkFailsIsFinishedByTheNextPressAndTheOneAfterTurnsItOn()
    {
        var controller = StartController();
        var game = OpenGame();
        _desktop.FailNextMarks(game);
        controller.ToggleBackdrop();
        Assert.True(game.IsMarkedFullscreen);
        _desktop.Move(game, Rect.FromPosition(200, 150, OpenedAt(100, 100).Outer.Size));

        controller.ToggleBackdrop();
        AssertBackdropOff(game, OpenedAt(200, 150));

        controller.ToggleBackdrop();
        AssertBackdropOn(game);
    }

    [Fact]
    public void AGameReplacedUnderItsHandleBeforeTheToggleLeavesTheNewcomerAlone()
    {
        var controller = StartController();
        var game = OpenGame();
        var newcomer = _desktop.ReplaceUnderItsHandle(game, _desktop.StartProcess(Notepad), FakeWindowSystem.Captioned,
            Rect.FromPosition(50, 50, new Size(640, 480)));

        controller.ToggleBackdrop();

        Assert.Empty(newcomer.PortChanges);
        Assert.Empty(_desktop.VisibleBackdropsOn(Primary));
    }

    [Fact]
    public void AToggledOffGameReplacedUnderItsHandleIsNotToggledOnOntoTheNewcomer()
    {
        var controller = StartController();
        var game = OpenGame();
        controller.ToggleBackdrop();
        var newcomer = _desktop.ReplaceUnderItsHandle(game, _desktop.StartProcess(Dota), FakeWindowSystem.Captioned,
            Rect.FromPosition(50, 50, new Size(640, 480)));

        controller.ToggleBackdrop();

        Assert.Empty(newcomer.PortChanges);
        Assert.Empty(_desktop.VisibleBackdropsOn(Primary));
    }
}
