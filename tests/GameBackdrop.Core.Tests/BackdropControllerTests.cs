using System.Text.Json;
using GameBackdrop.Core.Controller;
using GameBackdrop.Core.Geometry;
using GameBackdrop.Core.Games;
using GameBackdrop.Core.Settings;
using GameBackdrop.Core.WindowSystem;

namespace GameBackdrop.Core.Tests;

public sealed class BackdropControllerTests
{
    private const string Dota = @"C:\Games\dota 2 beta\game\bin\win64\dota2.exe";
    private const string Novel = @"D:\VN\Novel\novel.exe";
    private const string Notepad = @"C:\Windows\System32\notepad.exe";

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

    private static void AssertUntouched(FakeWindow window, WindowFrame original)
    {
        Assert.Equal(original.Style, window.Style);
        Assert.Equal(original.Outer, window.Outer);
    }

    [Fact]
    public void AWindowedGameLosesItsBorderAndIsCentredOnItsMonitorAtItsOwnSize()
    {
        StartController();

        var game = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600));

        Assert.False(game.HasBorder);
        Assert.Equal(new Rect(560, 240, 1360, 840), game.Outer);
        Assert.Equal(game.Outer, game.Client);
    }

    [Fact]
    public void AWindowedGameOnAnotherMonitorIsCentredOnThatMonitor()
    {
        StartController();

        var game = _desktop.OpenWindowed(_desktop.StartProcess(Novel), new Size(1280, 720), left: 2000, top: 0);

        Assert.False(game.HasBorder);
        Assert.Equal(Rect.FromPosition(1920 + 640, -200 + 360, new Size(1280, 720)), game.Outer);
    }

    [Fact]
    public void AnOddSizedGameIsPlacedOnWholePixels()
    {
        StartController();

        var game = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(801, 601));

        Assert.Equal(Rect.FromPosition(559, 239, new Size(801, 601)), game.Outer);
    }

    [Fact]
    public void AGameWithAMenuBarKeepsItsClientSizeAndIsCentredWithItsMenu()
    {
        StartController();
        var outer = Rect.FromPosition(100, 100, new Size(800 + 16, 600 + 31 + FakeWindow.MenuHeight + 8));

        var game = _desktop.Open(_desktop.StartProcess(Novel), FakeWindowSystem.Captioned, outer, menu: true);

        Assert.False(game.HasBorder);
        Assert.Equal(new Size(800, 600), game.Client.Size);
        Assert.Equal(Rect.FromPosition(560, 230, new Size(800, 620)), game.Outer);
    }

    [Fact]
    public void AGameWhoseMenuBarWrapsOntoTwoRowsKeepsItsClientSize()
    {
        StartController();
        var menu = 2 * FakeWindow.MenuHeight;
        var outer = Rect.FromPosition(100, 100, new Size(400 + 16, 600 + 31 + menu + 8));

        var game = _desktop.Open(_desktop.StartProcess(Novel), FakeWindowSystem.Captioned, outer, menu: true, menuRows: 2);

        Assert.False(game.HasBorder);
        Assert.Equal(new Size(400, 600), game.Client.Size);
        Assert.Equal(Rect.FromPosition(760, 220, new Size(400, 640)), game.Outer);
    }

    [Fact]
    public void AGameLargerThanItsMonitorKeepsItsTopLeftOnTheMonitor()
    {
        StartController();

        var game = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(2000, 1200), left: 100, top: 100);

        Assert.Equal(Rect.FromPosition(0, 0, new Size(2000, 1200)), game.Outer);
    }

    [Fact]
    public void AGameWiderButNotTallerThanItsMonitorIsStillCentredVertically()
    {
        StartController();

        var game = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(2000, 600), left: 0, top: 0);

        Assert.Equal(Rect.FromPosition(0, 240, new Size(2000, 600)), game.Outer);
    }

    [Fact]
    public void ABorderlessFullscreenGameIsLeftAlone()
    {
        StartController();

        var game = _desktop.OpenPopup(_desktop.StartProcess(Dota), FakeWindowSystem.Primary.Bounds);

        AssertUntouched(game, new WindowFrame(FakeWindowSystem.Popup, FakeWindowSystem.Primary.Bounds));
        Assert.Empty(_desktop.FrameChanges);
    }

    [Fact]
    public void ACaptionedGameWhoseClientAreaFillsItsMonitorIsStrippedAndStillFillsIt()
    {
        StartController();
        var overhanging = new Rect(-8, -31, 1928, 1088); // the client area is exactly the monitor

        var game = _desktop.Open(_desktop.StartProcess(Dota), FakeWindowSystem.Captioned, overhanging);

        Assert.False(game.HasBorder);
        Assert.Equal(FakeWindowSystem.Primary.Bounds, game.Outer);
    }

    [Fact]
    public void ACaptionedGameWhoseClientAreaIsTheMonitorsSizeIsStrippedAndCentred()
    {
        StartController();

        var game = _desktop.OpenWindowed(_desktop.StartProcess(Dota), FakeWindowSystem.Primary.Bounds.Size, left: 100, top: 100);

        Assert.False(game.HasBorder);
        Assert.Equal(FakeWindowSystem.Primary.Bounds, game.Outer);
    }

    [Fact]
    public void AGameWhoseOuterRectButNotClientAreaCoversItsMonitorCountsAsWindowed()
    {
        StartController();
        // A thick-frame-only window: its outer rect covers the monitor, its client area is inset by the frame.
        var thickFrame = new WindowStyle(0x94040000, 0);
        var game = _desktop.Open(_desktop.StartProcess(Dota), thickFrame, new Rect(-8, 0, 1928, 1088));

        Assert.False(game.HasBorder);
        Assert.Equal(Rect.FromPosition(0, 4, new Size(1920, 1072)), game.Outer);
    }

    [Fact]
    public void AWindowThatOnlyFillsTheWorkAreaCountsAsWindowed()
    {
        StartController();

        var game = _desktop.OpenPopup(_desktop.StartProcess(Dota), FakeWindowSystem.Primary.WorkArea);

        Assert.NotEmpty(_desktop.FrameChanges);
        Assert.Equal(Rect.FromPosition(0, 24, FakeWindowSystem.Primary.WorkArea.Size), game.Outer);
    }

    [Fact]
    public void AnUnlistedProgramIsLeftAlone()
    {
        StartController();

        var other = _desktop.OpenWindowed(_desktop.StartProcess(Notepad), new Size(800, 600));

        Assert.True(other.HasBorder);
        Assert.Empty(_desktop.FrameChanges);
    }

    [Fact]
    public void ADisabledGameIsLeftAlone()
    {
        _games[0].Enabled = false;
        StartController();

        var game = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600));

        Assert.True(game.HasBorder);
        Assert.Empty(_desktop.FrameChanges);
    }

    [Fact]
    public void AGameEntryWithoutAnExePathMatchesNothingAndDoesNotStopOtherGames()
    {
        // As a settings file written by hand can have it: "exePath": null.
        _games.Insert(0, JsonSerializer.Deserialize<GameEntry>("""{"exePath": null}""") ?? throw new InvalidOperationException());
        StartController();

        var game = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600));

        Assert.False(game.HasBorder);
    }

    [Fact]
    public void AGameIsMatchedByItsFullPathWhateverTheCase()
    {
        StartController();

        var game = _desktop.OpenWindowed(_desktop.StartProcess(Dota.ToUpperInvariant()), new Size(800, 600));
        var sameNameElsewhere = _desktop.OpenWindowed(_desktop.StartProcess(@"E:\Other\dota2.exe"), new Size(800, 600));

        Assert.False(game.HasBorder);
        Assert.True(sameNameElsewhere.HasBorder);
    }

    [Fact]
    public void AGameAlreadyRunningWhenTheAppStartsIsRestyled()
    {
        var game = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600));

        StartController();

        Assert.False(game.HasBorder);
        Assert.Equal(new Rect(560, 240, 1360, 840), game.Outer);
    }

    [Fact]
    public void HiddenAndMinimisedWindowsAreNotTouched()
    {
        var process = _desktop.StartProcess(Dota);
        var hidden = _desktop.OpenWindowed(process, new Size(800, 600), show: false);
        var minimised = _desktop.OpenWindowed(_desktop.StartProcess(Novel), new Size(800, 600), show: false);
        minimised.IsVisible = true;
        minimised.IsMinimized = true;

        StartController();

        Assert.True(hidden.HasBorder);
        Assert.True(minimised.HasBorder);
    }

    [Fact]
    public void AGamesDialogsAndToolWindowsAreNotTouched()
    {
        StartController();
        var process = _desktop.StartProcess(Dota);
        var main = _desktop.OpenWindowed(process, new Size(800, 600));

        var dialog = _desktop.Open(process, FakeWindowSystem.Captioned, new Rect(100, 100, 400, 300), owner: main.Handle);
        var tool = _desktop.Open(process, FakeWindowSystem.Captioned with { ExStyle = WindowStyle.ExToolWindow }, new Rect(100, 100, 400, 300));

        Assert.True(dialog.HasBorder);
        Assert.True(tool.HasBorder);
        Assert.False(main.HasBorder);
    }

    [Fact]
    public void TheRealGameWindowReplacesASplashScreenWhichIsPutBack()
    {
        StartController();
        var process = _desktop.StartProcess(Novel);
        var splashRect = new Rect(100, 100, 500, 400);
        var splash = _desktop.OpenPopup(process, splashRect);

        var game = _desktop.OpenWindowed(process, new Size(1280, 720));

        Assert.False(game.HasBorder);
        Assert.Equal(Rect.FromPosition(320, 180, new Size(1280, 720)), game.Outer);
        AssertUntouched(splash, new WindowFrame(FakeWindowSystem.Popup, splashRect));
    }

    [Fact]
    public void ASmallerFramelessWindowDoesNotReplaceTheGameWindow()
    {
        StartController();
        var process = _desktop.StartProcess(Novel);
        var game = _desktop.OpenWindowed(process, new Size(1280, 720));
        var placed = game.Outer;

        var popup = _desktop.OpenPopup(process, new Rect(0, 0, 300, 200));

        Assert.Equal(placed, game.Outer);
        Assert.False(game.HasBorder);
        Assert.Equal(new Rect(0, 0, 300, 200), popup.Outer);
    }

    [Fact]
    public void QuittingRestoresEveryChangedGame()
    {
        var controller = StartController();
        var dota = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600), left: 50, top: 60);
        var novel = _desktop.OpenWindowed(_desktop.StartProcess(Novel), new Size(1280, 720), left: 2000, top: 10);
        var dotaOriginal = new WindowFrame(FakeWindowSystem.Captioned, Rect.FromPosition(50, 60, new Size(816, 639)));
        var novelOriginal = new WindowFrame(FakeWindowSystem.Captioned, Rect.FromPosition(2000, 10, new Size(1296, 759)));

        controller.Stop();

        AssertUntouched(dota, dotaOriginal);
        AssertUntouched(novel, novelOriginal);
    }

    [Fact]
    public void ARestoreThatFailsKeepsTheOriginalAndALaterRestorePutsTheGameBack()
    {
        var controller = StartController();
        var game = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600), left: 50, top: 60);
        game.FailNextChanges(ChangeResult.Failed);

        var notRestored = controller.RestoreAll();

        Assert.Single(notRestored);
        Assert.False(game.HasBorder);

        Assert.Empty(controller.RestoreAll());
        AssertUntouched(game, new WindowFrame(FakeWindowSystem.Captioned, Rect.FromPosition(50, 60, new Size(816, 639))));
    }

    [Fact]
    public void QuittingReportsAGameItCouldNotPutBackAndQuittingAgainRetriesIt()
    {
        var controller = StartController();
        var dota = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600), left: 50, top: 60);
        var novel = _desktop.OpenWindowed(_desktop.StartProcess(Novel), new Size(800, 600), left: 70, top: 80);
        dota.FailNextChanges(ChangeResult.Failed);

        var notRestored = controller.Stop();

        Assert.Equal(dota.Handle, Assert.Single(notRestored).Window);
        AssertUntouched(novel, new WindowFrame(FakeWindowSystem.Captioned, Rect.FromPosition(70, 80, new Size(816, 639))));

        Assert.Empty(controller.Stop());
        AssertUntouched(dota, new WindowFrame(FakeWindowSystem.Captioned, Rect.FromPosition(50, 60, new Size(816, 639))));
    }

    [Fact]
    public void AHalfFailedRestoreIsRetried()
    {
        var controller = StartController();
        var game = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600), left: 50, top: 60);
        game.FailNextChanges(ChangeResult.PartlyChanged);

        Assert.Single(controller.Stop());
        Assert.Empty(controller.Stop());

        AssertUntouched(game, new WindowFrame(FakeWindowSystem.Captioned, Rect.FromPosition(50, 60, new Size(816, 639))));
    }

    [Fact]
    public void ASplashScreenThatCouldNotBePutBackIsRetriedOnQuit()
    {
        var controller = StartController();
        var process = _desktop.StartProcess(Novel);
        var splashRect = new Rect(100, 100, 500, 400);
        var splash = _desktop.Open(process, FakeWindowSystem.Captioned, splashRect);
        splash.FailNextChanges(ChangeResult.Failed);

        var game = _desktop.OpenWindowed(process, new Size(1280, 720));

        Assert.False(game.HasBorder);
        Assert.False(splash.HasBorder);
        Assert.Empty(controller.Stop());
        AssertUntouched(splash, new WindowFrame(FakeWindowSystem.Captioned, splashRect));
        Assert.True(game.HasBorder);
    }

    [Fact]
    public void ARestyleThatHalfFailsIsStillPutBackOnQuit()
    {
        var controller = StartController();
        var process = _desktop.StartProcess(Dota);
        var game = _desktop.OpenWindowed(process, new Size(800, 600), left: 50, top: 60, show: false);
        game.FailNextChanges(ChangeResult.PartlyChanged);
        _desktop.Show(game);
        Assert.False(game.HasBorder); // the styles changed, the rect didn't

        Assert.Empty(controller.Stop());

        AssertUntouched(game, new WindowFrame(FakeWindowSystem.Captioned, Rect.FromPosition(50, 60, new Size(816, 639))));
    }

    [Fact]
    public void QuittingLeavesAFullscreenGameAlone()
    {
        var controller = StartController();
        _desktop.OpenPopup(_desktop.StartProcess(Dota), FakeWindowSystem.Primary.Bounds);

        controller.Stop();

        Assert.Empty(_desktop.FrameChanges);
    }

    [Fact]
    public void AGameThatExitsNeedsNothingRestored()
    {
        var controller = StartController();
        var game = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600));
        _desktop.Close(game);
        var changesBeforeQuit = _desktop.FrameChanges.Count;

        controller.Stop();

        Assert.Equal(changesBeforeQuit, _desktop.FrameChanges.Count);
    }

    [Fact]
    public void QuittingLeavesAloneAnotherProgramThatGotAnExitedGamesWindowHandle()
    {
        var controller = StartController();
        var game = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600));
        _desktop.CloseWithEventPending(game);
        var otherRect = new Rect(300, 300, 900, 800);
        var other = _desktop.OpenWithReusedHandle(game, _desktop.StartProcess(Notepad), FakeWindowSystem.Captioned, otherRect, show: false);
        other.IsVisible = true;

        controller.Stop();

        AssertUntouched(other, new WindowFrame(FakeWindowSystem.Captioned, otherRect));
    }

    [Fact]
    public void ReplacingASplashLeavesAloneAnotherProgramThatGotTheSplashHandle()
    {
        StartController();
        var process = _desktop.StartProcess(Novel);
        var splash = _desktop.Open(process, FakeWindowSystem.Captioned, new Rect(100, 100, 500, 400));
        _desktop.CloseWithEventPending(splash);
        var otherRect = new Rect(300, 300, 900, 800);
        var other = _desktop.OpenWithReusedHandle(splash, _desktop.StartProcess(Notepad), FakeWindowSystem.Captioned, otherRect, show: false);
        other.IsVisible = true;

        var game = _desktop.OpenWindowed(process, new Size(1280, 720));

        Assert.False(game.HasBorder);
        AssertUntouched(other, new WindowFrame(FakeWindowSystem.Captioned, otherRect));
    }

    [Fact]
    public void ALateDestroyEventForAReusedHandleDoesNotForgetTheGameNowUsingIt()
    {
        var old = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600), show: false);
        _desktop.CloseWithEventPending(old);
        var game = _desktop.OpenWithReusedHandle(old, _desktop.StartProcess(Dota), FakeWindowSystem.Captioned,
            Rect.FromPosition(50, 60, new Size(816, 639)), show: false);
        game.IsVisible = true;
        var controller = StartController();
        Assert.False(game.HasBorder);

        _desktop.Raise(WindowEventKind.Destroyed, old);
        controller.Stop();

        AssertUntouched(game, new WindowFrame(FakeWindowSystem.Captioned, Rect.FromPosition(50, 60, new Size(816, 639))));
    }

    [Fact]
    public void AGameWindowThatGetsATrackedWindowsOldHandleIsHandledAsNew()
    {
        var controller = StartController();
        var old = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600));
        _desktop.CloseWithEventPending(old); // its Destroyed event is lost or still queued

        var novel = _desktop.OpenWithReusedHandle(old, _desktop.StartProcess(Novel), FakeWindowSystem.Captioned,
            Rect.FromPosition(70, 80, new Size(1296, 759)));

        Assert.False(novel.HasBorder);
        Assert.Equal(Rect.FromPosition(320, 180, new Size(1280, 720)), novel.Outer);
        controller.Stop();
        AssertUntouched(novel, new WindowFrame(FakeWindowSystem.Captioned, Rect.FromPosition(70, 80, new Size(1296, 759))));
    }

    [Fact]
    public void AGamesNewWindowThatGetsItsOldWindowsHandleIsHandledAsNewAndPutBackAsItself()
    {
        var controller = StartController();
        var process = _desktop.StartProcess(Dota);
        var old = _desktop.OpenWindowed(process, new Size(800, 600), left: 50, top: 60);
        _desktop.CloseWithEventPending(old);
        var replacementRect = Rect.FromPosition(200, 250, new Size(1296, 759));

        var replacement = _desktop.OpenWithReusedHandle(old, process, FakeWindowSystem.Captioned, replacementRect);
        Assert.False(replacement.HasBorder);
        Assert.Equal(Rect.FromPosition(320, 180, new Size(1280, 720)), replacement.Outer);

        _desktop.Raise(WindowEventKind.Destroyed, old);
        controller.Stop();

        AssertUntouched(replacement, new WindowFrame(FakeWindowSystem.Captioned, replacementRect));
    }

    [Fact]
    public void AGameMinimisedOrDisabledByItsOwnDialogAtQuitIsStillPutBack()
    {
        const uint WS_MINIMIZE = 0x20000000, WS_DISABLED = 0x08000000, WS_VISIBLE = 0x10000000;
        var controller = StartController();
        var game = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600), left: 50, top: 60);
        game.Style = game.Style with { Style = (game.Style.Style | WS_MINIMIZE | WS_DISABLED) & ~WS_VISIBLE };

        Assert.Empty(controller.Stop());

        Assert.True(game.HasBorder);
        Assert.Equal(Rect.FromPosition(50, 60, new Size(816, 639)), game.Outer);
    }

    [Fact]
    public void QuittingLeavesAloneAGamesNewWindowWithItsOldWindowsHandleNotYetSeen()
    {
        var controller = StartController();
        var process = _desktop.StartProcess(Dota);
        var old = _desktop.OpenWindowed(process, new Size(800, 600), left: 50, top: 60);
        _desktop.CloseWithEventPending(old);
        var replacementRect = Rect.FromPosition(200, 250, new Size(1296, 759));
        var replacement = _desktop.OpenWithReusedHandle(old, process, FakeWindowSystem.Captioned, replacementRect, show: false);
        replacement.IsVisible = true;

        controller.Stop();

        AssertUntouched(replacement, new WindowFrame(FakeWindowSystem.Captioned, replacementRect));
    }

    [Fact]
    public void ALateDestroyEventForAGamesOldWindowForgetsItWhenItsNewWindowHasTheHandle()
    {
        var controller = StartController();
        var process = _desktop.StartProcess(Dota);
        var old = _desktop.OpenWindowed(process, new Size(800, 600), left: 50, top: 60);
        _desktop.CloseWithEventPending(old);
        var replacementRect = Rect.FromPosition(200, 250, new Size(1296, 759));
        var replacement = _desktop.OpenWithReusedHandle(old, process, FakeWindowSystem.Captioned, replacementRect, show: false);
        replacement.IsVisible = true;

        _desktop.Raise(WindowEventKind.Destroyed, old);

        Assert.Empty(controller.TrackedWindows);
        controller.Stop();
        AssertUntouched(replacement, new WindowFrame(FakeWindowSystem.Captioned, replacementRect));
    }

    [Fact]
    public void AWindowedGameWindowThatGetsAFullscreenWindowsOldHandleInTheSameGameIsRestyled()
    {
        StartController();
        var process = _desktop.StartProcess(Dota);
        var fullscreen = _desktop.OpenPopup(process, FakeWindowSystem.Primary.Bounds);
        _desktop.CloseWithEventPending(fullscreen);

        var windowed = _desktop.OpenWithReusedHandle(fullscreen, process, FakeWindowSystem.Captioned,
            Rect.FromPosition(100, 100, new Size(816, 639)));

        Assert.False(windowed.HasBorder);
        Assert.Equal(new Rect(560, 240, 1360, 840), windowed.Outer);
    }

    [Fact]
    public void AGameThatChangesItsOwnFrameAfterTheRestyleIsStillPutBackOnQuit()
    {
        var controller = StartController();
        var game = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600), left: 50, top: 60);
        game.Style = game.Style with { ExStyle = game.Style.ExStyle | WindowStyle.ExClientEdge };

        Assert.Empty(controller.Stop());

        AssertUntouched(game, new WindowFrame(FakeWindowSystem.Captioned, Rect.FromPosition(50, 60, new Size(816, 639))));
    }

    [Fact]
    public void AGameThatPutsItsTitleBarBackAndIsShownAgainKeepsItsFirstOriginal()
    {
        var controller = StartController();
        var game = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600), left: 50, top: 60);
        game.Style = FakeWindowSystem.Captioned;
        game.Outer = Rect.FromPosition(400, 300, new Size(816, 639));
        _desktop.Show(game);

        controller.Stop();

        AssertUntouched(game, new WindowFrame(FakeWindowSystem.Captioned, Rect.FromPosition(50, 60, new Size(816, 639))));
    }

    [Fact]
    public void ASplashThatChangedItsOwnFrameIsStillPutBackWhenTheGameWindowReplacesIt()
    {
        StartController();
        var process = _desktop.StartProcess(Novel);
        var splashRect = new Rect(100, 100, 500, 400);
        var splash = _desktop.Open(process, FakeWindowSystem.Captioned, splashRect);
        splash.Style = splash.Style with { ExStyle = splash.Style.ExStyle | WindowStyle.ExClientEdge };

        _desktop.OpenWindowed(process, new Size(1280, 720));

        AssertUntouched(splash, new WindowFrame(FakeWindowSystem.Captioned, splashRect));
    }

    [Fact]
    public void AGamesNewPopupWithItsOldPopupsHandleAndTheSameFrameStylesIsHandledAsNew()
    {
        var controller = StartController();
        var process = _desktop.StartProcess(Dota);
        var captionedPopup = new WindowStyle(FakeWindowSystem.Popup.Style | WindowStyle.Caption | WindowStyle.ThickFrame, 0);
        var old = _desktop.Open(process, captionedPopup, Rect.FromPosition(50, 60, new Size(816, 639)));
        Assert.False(old.HasBorder);
        _desktop.CloseWithEventPending(old);
        var replacementRect = Rect.FromPosition(200, 250, new Size(1280, 720));

        var replacement = _desktop.OpenWithReusedHandle(old, process, old.Style, replacementRect);
        _desktop.Raise(WindowEventKind.Destroyed, old);
        controller.Stop();

        AssertUntouched(replacement, new WindowFrame(FakeWindowSystem.Popup, replacementRect));
    }

    [Fact]
    public void AShownEventPostedBeforeItsWindowWasDestroyedHandlesTheWindowNowUsingTheHandleAsNew()
    {
        var process = _desktop.StartProcess(Dota);
        var old = _desktop.Open(process, FakeWindowSystem.Captioned, Rect.FromPosition(50, 60, new Size(816, 639)), show: false);
        var controller = StartController(); // describes the hidden window, without tracking it
        old.IsVisible = true;               // its Shown event is posted, not yet handled
        _desktop.CloseWithEventPending(old);
        var replacementRect = Rect.FromPosition(200, 250, new Size(1296, 759));
        var replacement = _desktop.OpenWithReusedHandle(old, process, FakeWindowSystem.Captioned, replacementRect, show: false);
        replacement.IsVisible = true;

        _desktop.RaiseStale(WindowEventKind.Shown, old);
        Assert.False(replacement.HasBorder);
        _desktop.RaiseStale(WindowEventKind.Destroyed, old);
        Assert.Single(controller.TrackedWindows);
        Assert.Empty(controller.Stop());

        AssertUntouched(replacement, new WindowFrame(FakeWindowSystem.Captioned, replacementRect));
    }

    [Fact]
    public void AfterQuittingNewGameWindowsAreLeftAlone()
    {
        var controller = StartController();
        controller.Stop();

        var game = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600));

        Assert.True(game.HasBorder);
    }

    [Fact]
    public void AGameTheAppMayNotTouchIsLeftAsItIsAndNotRestoredOnQuit()
    {
        var controller = StartController();
        var game = _desktop.OpenWindowed(_desktop.StartProcess(Dota, elevated: true), new Size(800, 600));
        var attempts = _desktop.FrameChanges.Count;

        controller.Stop();

        Assert.True(game.HasBorder);
        Assert.Equal(attempts, _desktop.FrameChanges.Count);
    }

    [Fact]
    public void AGameRunningAsAdministratorIsLeftUntouchedAndRaisesTheAdministratorNotice()
    {
        var controller = StartController();
        var notices = new List<GameEntry>();
        controller.GameRunsAsAdministrator += notices.Add;

        var game = _desktop.OpenWindowed(_desktop.StartProcess(Dota, elevated: true), new Size(800, 600), left: 50, top: 60);

        AssertUntouched(game, new WindowFrame(FakeWindowSystem.Captioned, Rect.FromPosition(50, 60, new Size(816, 639))));
        Assert.Equal("Dota 2", Assert.Single(notices).DisplayName);
        Assert.Empty(_desktop.Backdrops);
    }

    [Fact]
    public void AGameRunningAsAdministratorIsNotRetriedAsItsWindowIsShownActivatedOrMoved()
    {
        var controller = StartController();
        var notices = 0;
        controller.GameRunsAsAdministrator += _ => notices++;
        var game = _desktop.OpenWindowed(_desktop.StartProcess(Dota, elevated: true), new Size(800, 600));
        var attempts = _desktop.FrameChanges.Count;

        _desktop.Hide(game);
        _desktop.Show(game);
        _desktop.UserActivates(game);
        _desktop.Move(game, Rect.FromPosition(2000, 0, new Size(816, 639))); // to the other monitor
        _desktop.Minimise(game);
        _desktop.Restore(game);

        Assert.Equal(attempts, _desktop.FrameChanges.Count);
        Assert.Equal(1, notices);
        Assert.True(game.HasBorder);
    }

    [Fact]
    public void TheAdministratorNoticeComesOncePerLaunchEvenWhenTheGameOpensAnotherWindow()
    {
        var controller = StartController();
        var notices = 0;
        controller.GameRunsAsAdministrator += _ => notices++;
        var process = _desktop.StartProcess(Dota, elevated: true);
        var splash = _desktop.OpenPopup(process, Rect.FromPosition(700, 400, new Size(500, 300)));

        _desktop.Close(splash); // the launcher closes before the real game window shows
        var main = _desktop.OpenWindowed(process, new Size(1280, 720));
        _desktop.OpenWindowed(process, new Size(1600, 900)); // and a later, larger one replaces it

        Assert.Equal(1, notices);
        Assert.True(main.HasBorder);
    }

    [Fact]
    public void EachLaunchOfAGameRunningAsAdministratorGetsItsOwnNotice()
    {
        var controller = StartController();
        var notices = 0;
        controller.GameRunsAsAdministrator += _ => notices++;
        var first = _desktop.StartProcess(Dota, elevated: true);
        _desktop.Close(_desktop.OpenWindowed(first, new Size(800, 600)));

        var second = _desktop.StartProcess(Dota, elevated: true);
        _desktop.Close(_desktop.OpenWindowed(second, new Size(800, 600)));
        // Windows recycles process ids: a third launch with the first one's id is still a new launch.
        _desktop.OpenWindowed(_desktop.StartProcess(Dota, elevated: true, reusingIdOf: first), new Size(800, 600));

        Assert.Equal(3, notices);
    }

    [Fact]
    public void EachGameRunningAsAdministratorGetsItsOwnNotice()
    {
        var controller = StartController();
        var notices = new List<string?>();
        controller.GameRunsAsAdministrator += g => notices.Add(g.DisplayName);

        _desktop.OpenWindowed(_desktop.StartProcess(Dota, elevated: true), new Size(800, 600));
        _desktop.OpenWindowed(_desktop.StartProcess(Novel, elevated: true), new Size(1280, 720));
        _desktop.OpenWindowed(_desktop.StartProcess(Novel), new Size(1280, 720));

        Assert.Equal(["Dota 2", "Novel"], notices);
    }

    [Fact]
    public void AGameRunningAsAdministratorFoundAtStartRaisesTheNotice()
    {
        _desktop.OpenWindowed(_desktop.StartProcess(Dota, elevated: true), new Size(800, 600));
        var controller = new BackdropController(_desktop, new GameList(_games));
        var notices = 0;
        controller.GameRunsAsAdministrator += _ => notices++;

        controller.Start();

        Assert.Equal(1, notices);
    }

    [Fact]
    public void ShowingARestyledGameAgainDoesNotRestyleItTwice()
    {
        var controller = StartController();
        var game = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600), left: 50, top: 60);

        _desktop.Show(game);
        controller.Stop();

        AssertUntouched(game, new WindowFrame(FakeWindowSystem.Captioned, Rect.FromPosition(50, 60, new Size(816, 639))));
    }
}
