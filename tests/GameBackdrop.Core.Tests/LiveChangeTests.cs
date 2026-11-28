using GameBackdrop.Core.Controller;
using GameBackdrop.Core.Games;
using GameBackdrop.Core.Geometry;
using GameBackdrop.Core.Settings;
using GameBackdrop.Core.WindowSystem;

namespace GameBackdrop.Core.Tests;

/// <summary>A game that changes its own window while it runs: fullscreen and back, resolution changes, a launcher.</summary>
public sealed class LiveChangeTests
{
    private const string Dota = @"C:\Games\dota 2 beta\game\bin\win64\dota2.exe";
    private const string Novel = @"D:\VN\Novel\novel.exe";
    private const string Notepad = @"C:\Windows\System32\notepad.exe";

    private static readonly MonitorInfo Primary = FakeWindowSystem.Primary;
    private static readonly MonitorInfo Secondary = FakeWindowSystem.Secondary;
    private static readonly Rect NewcomerRect = Rect.FromPosition(300, 200, new Size(416, 339));

    private readonly FakeWindowSystem _desktop = new();
    private readonly ManualTime _time = new();
    private readonly List<GameEntry> _games =
    [
        new() { ExePath = Dota, DisplayName = "Dota 2" },
        new() { ExePath = Novel, DisplayName = "Novel" },
    ];

    private BackdropController StartController()
    {
        var controller = new BackdropController(_desktop, new GameList(_games), _time);
        controller.Start();
        return controller;
    }

    /// <summary>An 800x600 windowed game at 100,100, so restyled to 800x600 at 560,240.</summary>
    private FakeWindow OpenGame(int left = 100, int top = 100) =>
        _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600), left, top);

    private static readonly WindowFrame GameOriginal =
        new(FakeWindowSystem.Captioned, Rect.FromPosition(100, 100, new Size(816, 639)));

    private FakeBackdrop BackdropOver(MonitorInfo monitor)
    {
        var backdrop = Assert.Single(_desktop.VisibleBackdropsOn(monitor));
        Assert.Equal(monitor.Bounds, backdrop.Bounds);
        return backdrop;
    }

    private void AssertBackdroppedAndMarked(FakeWindow game, MonitorInfo monitor)
    {
        Assert.Same(BackdropOver(monitor), _desktop.DirectlyBehind(game));
        Assert.True(game.IsMarkedFullscreen);
        Assert.True(_desktop.TaskbarCovered(monitor));
    }

    private void AssertNoVisibleBackdropAndNotMarked(FakeWindow game)
    {
        Assert.Empty(_desktop.VisibleBackdropsOn(Primary));
        Assert.Empty(_desktop.VisibleBackdropsOn(Secondary));
        Assert.False(game.IsMarkedFullscreen);
    }

    private static void AssertFrame(FakeWindow window, WindowFrame frame)
    {
        Assert.Equal(frame.Style, window.Style);
        Assert.Equal(frame.Outer, window.Outer);
    }

    // --- Windowed to fullscreen ---

    [Fact]
    public void ARestyledGameThatSwitchesToFullscreenLosesItsBackdropAndMarkAndKeepsItsOwnMode()
    {
        var controller = StartController();
        var game = OpenGame();

        _desktop.SetOwnFrame(game, FakeWindowSystem.Popup, Primary.Bounds);

        AssertNoVisibleBackdropAndNotMarked(game);
        AssertFrame(game, new WindowFrame(FakeWindowSystem.Popup, Primary.Bounds));
        Assert.Equal(TrackedState.Fullscreen, Assert.Single(controller.TrackedWindows).State);
    }

    [Fact]
    public void ACaptionedGameThatResizesToItsMonitorSSizeWhileStrippedKeepsItsBackdropAndQuittingPutsItsTitleBarBack()
    {
        // The game still has its title bar as far as it knows: a client area of the monitor's
        // size is a resolution change, as it is for a captioned game the app first sees that way.
        var controller = StartController();
        var game = OpenGame();
        var stripped = game.Style;

        _desktop.SetOwnFrame(game, stripped, Primary.Bounds);

        AssertFrame(game, new WindowFrame(stripped, Primary.Bounds));
        AssertBackdroppedAndMarked(game, Primary);
        Assert.Equal(TrackedState.Restyled, Assert.Single(controller.TrackedWindows).State);
        Assert.Empty(controller.Stop());
        AssertFrame(game, GameOriginal);
        Assert.False(game.IsMarkedFullscreen);
    }

    /// <summary>A frameless game with a resize border (no title bar): stripping it changes its style.</summary>
    private static readonly WindowStyle ThickPopup = new(FakeWindowSystem.Popup.Style | WindowStyle.WS_THICKFRAME, 0);

    /// <summary>A <see cref="ThickPopup"/> game with an 800x600 client area at 108,108, restyled to 800x600 at 560,240.</summary>
    private FakeWindow OpenThickPopupGame(bool menu = false) =>
        _desktop.Open(_desktop.StartProcess(Dota), ThickPopup, Rect.FromPosition(100, 100, new Size(816, menu ? 628 : 608)), menu: menu);

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // its frame isn't the same all round: the client area is measured into place
    public void AFramelessGameThatFillsItsMonitorWhileStillStrippedGetsItsOwnStyleBackAndStaysFillingIt(bool menu)
    {
        var controller = StartController();
        var game = OpenThickPopupGame(menu);
        var stripped = game.Style;
        Assert.NotEqual(ThickPopup, stripped);
        var menuHeight = menu ? FakeWindow.MenuHeight : 0;

        _desktop.SetOwnFrame(game, stripped, new Rect(0, -menuHeight, 1920, 1080));

        Assert.Equal(ThickPopup, game.Style);
        Assert.Equal(Primary.Bounds, game.Client);
        AssertNoVisibleBackdropAndNotMarked(game);
        Assert.Equal(TrackedState.Fullscreen, Assert.Single(controller.TrackedWindows).State);

        // Nothing of the app's is left on it, so quitting leaves it as it is.
        var changes = _desktop.FrameChanges.Count;
        Assert.Empty(controller.Stop());
        Assert.Equal(changes, _desktop.FrameChanges.Count);
        Assert.Equal(ThickPopup, game.Style);
        Assert.Equal(Primary.Bounds, game.Client);
    }

    [Fact]
    public void PuttingAReleasedGameSOwnStyleBackIsRetriedOnQuitWhenItFails()
    {
        var controller = StartController();
        var game = OpenThickPopupGame();
        var stripped = game.Style;
        _desktop.FailNextChanges(game, ChangeResult.Failed);

        _desktop.SetOwnFrame(game, stripped, Primary.Bounds);

        Assert.Equal(stripped, game.Style);
        AssertNoVisibleBackdropAndNotMarked(game);
        Assert.Empty(controller.Stop());
        Assert.Equal(ThickPopup, game.Style);
        Assert.Equal(Primary.Bounds, game.Client);
    }

    [Fact]
    public void QuittingLeavesAGameThatWentFullscreenInItsOwnMode()
    {
        var controller = StartController();
        var game = OpenGame();
        _desktop.SetOwnFrame(game, FakeWindowSystem.Popup, Primary.Bounds);
        var changes = _desktop.FrameChanges.Count;

        Assert.Empty(controller.Stop());

        AssertFrame(game, new WindowFrame(FakeWindowSystem.Popup, Primary.Bounds));
        Assert.Equal(changes, _desktop.FrameChanges.Count);
        Assert.All(_desktop.Backdrops.Values, b => Assert.True(b.IsDestroyed));
    }

    [Fact]
    public void AFailedUnmarkWhenTheGameGoesFullscreenIsRetriedOnQuitWithoutTouchingItsFrame()
    {
        var controller = StartController();
        var game = OpenGame();
        _desktop.FailNextMarks(game);

        _desktop.SetOwnFrame(game, FakeWindowSystem.Popup, Primary.Bounds);

        Assert.True(game.IsMarkedFullscreen);
        Assert.Empty(_desktop.VisibleBackdropsOn(Primary));
        var changes = _desktop.FrameChanges.Count;
        Assert.Empty(controller.Stop());
        Assert.False(game.IsMarkedFullscreen);
        AssertFrame(game, new WindowFrame(FakeWindowSystem.Popup, Primary.Bounds));
        Assert.Equal(changes, _desktop.FrameChanges.Count);
    }

    [Fact]
    public void ACaptionedGameWhoseClientAreaIsItsMonitorSSizeKeepsItsBackdropOnceStripped()
    {
        var controller = StartController();
        var game = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(1920, 1080), left: 0, top: 0);

        _desktop.Move(game, game.Outer); // any later change of place, its own included

        Assert.Equal(Primary.Bounds, game.Outer);
        AssertBackdroppedAndMarked(game, Primary);
        Assert.Equal(TrackedState.Restyled, Assert.Single(controller.TrackedWindows).State);
    }

    // --- Fullscreen to windowed ---

    [Fact]
    public void AFullscreenGameThatSwitchesToWindowedIsRestyledCentredAndBackdropped()
    {
        StartController();
        var game = _desktop.OpenPopup(_desktop.StartProcess(Dota), Primary.Bounds);
        Assert.Empty(_desktop.Backdrops);

        _desktop.SetOwnFrame(game, FakeWindowSystem.Captioned, Rect.FromPosition(100, 100, new Size(1296, 759)));

        Assert.False(game.HasBorder);
        Assert.Equal(Rect.FromPosition(320, 180, new Size(1280, 720)), game.Outer);
        AssertBackdroppedAndMarked(game, Primary);
    }

    [Fact]
    public void QuittingPutsBackAGameThatWentWindowedAsItWasBeforeTheAppRestyledIt()
    {
        var controller = StartController();
        var game = _desktop.OpenPopup(_desktop.StartProcess(Dota), Primary.Bounds);
        var windowed = new WindowFrame(FakeWindowSystem.Captioned, Rect.FromPosition(100, 100, new Size(1296, 759)));
        _desktop.SetOwnFrame(game, windowed.Style, windowed.Outer);

        Assert.Empty(controller.Stop());

        AssertFrame(game, windowed);
        Assert.False(game.IsMarkedFullscreen);
    }

    [Fact]
    public void AGameThatGoesFullscreenAndBackToWindowedGetsItsBackdropAgainAndQuittingPutsBackItsFirstFrame()
    {
        var controller = StartController();
        var game = OpenGame();
        _desktop.SetOwnFrame(game, FakeWindowSystem.Popup, Primary.Bounds);

        _desktop.SetOwnFrame(game, FakeWindowSystem.Captioned, Rect.FromPosition(300, 300, new Size(816, 639)));

        Assert.False(game.HasBorder);
        Assert.Equal(Rect.FromPosition(560, 240, new Size(800, 600)), game.Outer);
        AssertBackdroppedAndMarked(game, Primary);
        Assert.Empty(controller.Stop());
        AssertFrame(game, GameOriginal);
        Assert.All(_desktop.Backdrops.Values, b => Assert.True(b.IsDestroyed));
    }

    // --- Resolution changes ---

    [Fact]
    public void ARestyledGameThatChangesItsResolutionIsCentredAgainWithItsBackdropBehindIt()
    {
        var controller = StartController();
        var game = OpenGame();

        _desktop.ResizeClient(game, new Size(1280, 720));

        Assert.False(game.HasBorder);
        Assert.Equal(Rect.FromPosition(320, 180, new Size(1280, 720)), game.Outer);
        AssertBackdroppedAndMarked(game, Primary);
        Assert.Empty(controller.Stop());
        AssertFrame(game, GameOriginal);
    }

    [Fact]
    public void AGameThatPutsItsTitleBarBackOnAResolutionChangeIsStrippedAgainAtItsNewSize()
    {
        StartController();
        var game = OpenGame();

        _desktop.SetOwnFrame(game, FakeWindowSystem.Captioned, Rect.FromPosition(560, 240, new Size(1296, 759)));

        Assert.False(game.HasBorder);
        Assert.Equal(Rect.FromPosition(320, 180, new Size(1280, 720)), game.Outer);
        AssertBackdroppedAndMarked(game, Primary);
    }

    [Fact]
    public void AGameOnTheSecondMonitorThatChangesItsResolutionIsCentredAgainThere()
    {
        StartController();
        var game = OpenGame(left: 2500);

        _desktop.ResizeClient(game, new Size(1280, 720));

        Assert.Equal(Rect.FromPosition(1920 + 640, -200 + 360, new Size(1280, 720)), game.Outer);
        AssertBackdroppedAndMarked(game, Secondary);
        Assert.Empty(_desktop.VisibleBackdropsOn(Primary));
    }

    [Fact]
    public void AGameThatResizesAboutItsCentreIsLeftWhereItIs()
    {
        StartController();
        var game = OpenGame();
        var changes = _desktop.FrameChanges.Count;

        _desktop.Move(game, Rect.FromPosition(320, 180, new Size(1280, 720)));

        Assert.Equal(changes, _desktop.FrameChanges.Count);
        AssertBackdroppedAndMarked(game, Primary);
    }

    [Fact]
    public void AGameMovedToTheCentreOfTheOtherMonitorTakesItsBackdropThere()
    {
        StartController();
        var game = OpenGame();
        var changes = _desktop.FrameChanges.Count;

        _desktop.Move(game, Rect.FromPosition(1920 + 880, -200 + 420, new Size(800, 600)));

        Assert.Equal(changes, _desktop.FrameChanges.Count);
        AssertBackdroppedAndMarked(game, Secondary);
        Assert.Empty(_desktop.VisibleBackdropsOn(Primary));
    }

    // --- A switch made while the window is hidden ---

    [Fact]
    public void ARestyledGameThatHidesItsWindowToGoFullscreenIsReleasedWhenItShowsAgain()
    {
        StartController();
        var game = OpenGame();
        _desktop.Hide(game);
        _desktop.SetOwnFrame(game, FakeWindowSystem.Popup, Primary.Bounds);

        _desktop.Show(game);

        AssertNoVisibleBackdropAndNotMarked(game);
        AssertFrame(game, new WindowFrame(FakeWindowSystem.Popup, Primary.Bounds));
    }

    [Fact]
    public void AFullscreenGameThatHidesItsWindowToGoWindowedIsRestyledWhenItShowsAgain()
    {
        StartController();
        var game = _desktop.OpenPopup(_desktop.StartProcess(Dota), Primary.Bounds);
        _desktop.Hide(game);
        _desktop.SetOwnFrame(game, FakeWindowSystem.Captioned, Rect.FromPosition(100, 100, new Size(1296, 759)));

        _desktop.Show(game);

        Assert.Equal(Rect.FromPosition(320, 180, new Size(1280, 720)), game.Outer);
        AssertBackdroppedAndMarked(game, Primary);
    }

    // --- Never fighting the game ---

    [Fact]
    public void TheAppSOwnRestyleAndReCentringSetOffNoFurtherChange()
    {
        StartController();
        var game = OpenGame();
        Assert.Single(_desktop.FrameChanges);

        _desktop.ResizeClient(game, new Size(1280, 720));
        Assert.Equal(2, _desktop.FrameChanges.Count);

        // Its own LocationChanged events have been delivered; more of them change nothing either.
        _desktop.Move(game, game.Outer);
        _desktop.Move(game, game.Outer);
        Assert.Equal(2, _desktop.FrameChanges.Count);
        Assert.Equal(Rect.FromPosition(320, 180, new Size(1280, 720)), game.Outer);
    }

    [Fact]
    public void AGameThatAnswersEveryPlacementByResizingAgainWinsAfterAFewTriesAndIsFollowedAgainLater()
    {
        StartController();
        var game = OpenGame();
        game.AnswersFrameChange = w => w.Outer = Rect.FromPosition(w.Outer.Left, w.Outer.Top, new Size(w.Outer.Width + 10, w.Outer.Height + 10));

        _desktop.ResizeClient(game, new Size(1280, 720)); // without a limit, the fake throws: the controller never settles

        Assert.Equal(1 + BackdropController.MaxFights, _desktop.FrameChanges.Count);
        Assert.False(game.HasBorder);
        AssertBackdroppedAndMarked(game, Primary);

        game.AnswersFrameChange = null;
        _time.Advance(TimeSpan.FromSeconds(5));
        _desktop.ResizeClient(game, new Size(1024, 768));
        Assert.Equal(Rect.FromPosition(448, 156, new Size(1024, 768)), game.Outer);
    }

    [Fact]
    public void AGameThatAnswersEveryPlacementByMovingToTheOtherMonitorWinsAfterAFewTriesAndItsBackdropFollowsIt()
    {
        StartController();
        var game = OpenGame();
        var size = game.Outer.Size;
        game.AnswersFrameChange = w => w.Outer = w.Outer.Left >= 1920 ? Rect.FromPosition(100, 100, size) : Rect.FromPosition(2000, 0, size);
        var changes = _desktop.FrameChanges.Count;

        _desktop.Move(game, Rect.FromPosition(2000, 0, size)); // without a limit, the fake throws: the controller never settles

        Assert.Equal(changes + BackdropController.MaxFights, _desktop.FrameChanges.Count);
        Assert.Equal(Rect.FromPosition(100, 100, size), game.Outer); // where its last answer put it
        AssertBackdroppedAndMarked(game, Primary);
        Assert.Empty(_desktop.VisibleBackdropsOn(Secondary));
    }

    [Fact]
    public void AGameThatWinsAfterQuickResolutionChangesStillTakesItsBackdropToTheMonitorItMovesTo()
    {
        StartController();
        var game = OpenGame();
        _desktop.ResizeClient(game, new Size(1024, 768));
        _desktop.ResizeClient(game, new Size(1280, 720));
        _desktop.ResizeClient(game, new Size(640, 480));
        var changes = _desktop.FrameChanges.Count;

        // Resized again, and on the other monitor, within a second: the game wins and isn't placed.
        _desktop.Move(game, Rect.FromPosition(2500, 100, new Size(1024, 768)));

        Assert.Equal(changes, _desktop.FrameChanges.Count);
        AssertBackdroppedAndMarked(game, Secondary);
        Assert.Empty(_desktop.VisibleBackdropsOn(Primary));
        _desktop.Move(game, game.Outer);
        AssertBackdroppedAndMarked(game, Secondary);
    }

    [Fact]
    public void AGameThatAnswersEveryChangeBySwitchingBetweenFullscreenAndWindowedWinsAfterAFewTries()
    {
        var controller = StartController();
        var game = OpenThickPopupGame();
        var windowed = new WindowFrame(ThickPopup, Rect.FromPosition(100, 100, new Size(816, 608)));
        // Given its own style back it goes windowed; stripped, it fills its monitor.
        game.AnswersFrameChange = w => w.Outer = w.Style == ThickPopup ? windowed.Outer : Primary.Bounds;

        _desktop.SetOwnFrame(game, game.Style, Primary.Bounds); // without a limit, the fake throws: the controller never settles

        Assert.Equal(1 + BackdropController.MaxFights, _desktop.FrameChanges.Count);
        AssertFrame(game, windowed);
        AssertNoVisibleBackdropAndNotMarked(game);
        Assert.Empty(controller.Stop());
        AssertFrame(game, windowed);
    }

    [Fact]
    public void ResolutionChangesAWhileApartAreEachFollowed()
    {
        StartController();
        var game = OpenGame();

        foreach (var size in new[] { new Size(1024, 768), new Size(1280, 720), new Size(640, 480), new Size(800, 600), new Size(1600, 900) })
        {
            _time.Advance(TimeSpan.FromSeconds(10));
            _desktop.ResizeClient(game, size);
            Assert.Equal(Placement(size), game.Outer);
        }

        static Rect Placement(Size size) => Rect.FromPosition((1920 - size.Width) / 2, (1080 - size.Height) / 2, size);
    }

    // --- A launcher, then the game window ---

    [Fact]
    public void ALauncherWindowIsPutBackAndReleasedOnceTheGameWindowAppearsWhichAloneIsTrackedAndBackdropped()
    {
        var controller = StartController();
        var process = _desktop.StartProcess(Dota);
        var launcher = _desktop.OpenWindowed(process, new Size(400, 300), left: 40, top: 50);
        var launcherOriginal = new WindowFrame(FakeWindowSystem.Captioned, Rect.FromPosition(40, 50, new Size(416, 339)));
        Assert.False(launcher.HasBorder); // the launcher looked like the game at first

        var game = _desktop.OpenWindowed(process, new Size(1280, 720));

        AssertFrame(launcher, launcherOriginal);
        Assert.False(launcher.IsMarkedFullscreen);
        Assert.Equal(game.Handle, Assert.Single(controller.TrackedWindows).Window);
        Assert.Equal(Rect.FromPosition(320, 180, new Size(1280, 720)), game.Outer);
        AssertBackdroppedAndMarked(game, Primary);

        // The released launcher is no longer followed.
        var changes = _desktop.FrameChanges.Count;
        _desktop.ResizeClient(launcher, new Size(500, 400));
        Assert.Equal(changes, _desktop.FrameChanges.Count);
    }

    // --- The game's handle going to another window meanwhile ---

    [Fact]
    public void AGameReplacedWhileItIsStrippedAgainLeavesTheNewcomerAlone()
    {
        var controller = StartController();
        var game = OpenGame();
        var newcomer = ReplaceDuringNext(PortCall.OuterSizeFor, game);

        _desktop.SetOwnFrame(game, FakeWindowSystem.Captioned, Rect.FromPosition(560, 240, new Size(1296, 759)));

        AssertNewcomerKeptAsItWas(newcomer(), markedFullscreen: false);
        Assert.Empty(controller.TrackedWindows);
        Assert.All(_desktop.Backdrops.Values, b => Assert.True(b.IsDestroyed));
    }

    [Fact]
    public void AGameReplacedWhileItIsReleasedDoesNotUnmarkTheNewcomer()
    {
        var controller = StartController();
        var game = OpenGame();
        var newcomer = ReplaceDuringNext(PortCall.DestroyBackdrop, game, markedFullscreen: true);

        _desktop.SetOwnFrame(game, FakeWindowSystem.Popup, Primary.Bounds);

        AssertNewcomerKeptAsItWas(newcomer(), markedFullscreen: true);
        Assert.Empty(newcomer().PortChanges);
        Assert.Empty(controller.TrackedWindows);
    }

    [Fact]
    public void AFullscreenGameReplacedWhileItIsRestyledForWindowedLeavesTheNewcomerAlone()
    {
        var controller = StartController();
        var game = _desktop.OpenPopup(_desktop.StartProcess(Dota), Primary.Bounds);
        var newcomer = ReplaceDuringNext(PortCall.OuterSizeFor, game);

        _desktop.SetOwnFrame(game, FakeWindowSystem.Captioned, Rect.FromPosition(100, 100, new Size(1296, 759)));

        AssertNewcomerKeptAsItWas(newcomer(), markedFullscreen: false);
        Assert.Empty(newcomer().PortChanges);
        Assert.Empty(controller.TrackedWindows);
        Assert.Empty(_desktop.Backdrops);
    }

    [Fact]
    public void AGameReplacedWhileItsOwnStyleIsPutBackLeavesTheNewcomerAlone()
    {
        var controller = StartController();
        var game = OpenThickPopupGame();
        var newcomer = ReplaceDuringNext(PortCall.OuterSizeFor, game, markedFullscreen: true);

        _desktop.SetOwnFrame(game, game.Style, Primary.Bounds);

        AssertNewcomerKeptAsItWas(newcomer(), markedFullscreen: true);
        Assert.Empty(newcomer().PortChanges);
        Assert.Empty(controller.TrackedWindows);
    }

    private Func<FakeWindow> ReplaceDuringNext(PortCall call, FakeWindow game, bool markedFullscreen = false)
    {
        FakeWindow? newcomer = null;
        _desktop.DuringNext(call, () => newcomer = _desktop.ReplaceUnderItsHandle(
            game, _desktop.StartProcess(Notepad), FakeWindowSystem.Captioned, NewcomerRect, markedFullscreen));
        return () => newcomer ?? throw new InvalidOperationException($"No {call} ran.");
    }

    private static void AssertNewcomerKeptAsItWas(FakeWindow newcomer, bool markedFullscreen)
    {
        Assert.Equal(NewcomerRect, newcomer.Outer);
        Assert.Equal(FakeWindowSystem.Captioned, newcomer.Style);
        Assert.Equal(markedFullscreen, newcomer.IsMarkedFullscreen);
        Assert.Equal(0, newcomer.BackdropsShownBehind);
    }
}

/// <summary>A clock the test moves by hand.</summary>
public sealed class ManualTime : TimeProvider
{
    private DateTimeOffset _now = new(2026, 11, 16, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
