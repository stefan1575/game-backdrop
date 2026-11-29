using GameBackdrop.Core.Controller;
using GameBackdrop.Core.Geometry;
using GameBackdrop.Core.Games;
using GameBackdrop.Core.Settings;
using GameBackdrop.Core.WindowSystem;

namespace GameBackdrop.Core.Tests;

/// <summary>
/// The restart as administrator: this copy hands its games over to an elevated copy that takes
/// over. The elevated copy saves each window's frame as it finds it as the original, so it may
/// start only once every game is back as it was.
/// </summary>
public sealed class HandOverTests
{
    private const string Dota = @"C:\Games\dota 2 beta\game\bin\win64\dota2.exe";
    private const string Novel = @"D:\VN\Novel\novel.exe";

    private static readonly WindowFrame DotaOriginal =
        new(FakeWindowSystem.Captioned, Rect.FromPosition(50, 60, new Size(816, 639)));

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

    private void AssertRestyledWithBackdrop(FakeWindow game)
    {
        Assert.False(game.HasBorder);
        Assert.Equal(new Rect(560, 240, 1360, 840), game.Outer);
        Assert.Single(_desktop.VisibleBackdropsOn(FakeWindowSystem.Primary));
        Assert.True(game.IsMarkedFullscreen);
    }

    [Fact]
    public void AGameThatCannotBePutBackStopsTheHandOverAndThisCopyCarriesOn()
    {
        var controller = StartController();
        var dota = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600), left: 50, top: 60);
        _desktop.OpenWindowed(_desktop.StartProcess(Novel, elevated: true), new Size(800, 600));
        _desktop.FailNextChanges(dota, ChangeResult.Failed, ChangeResult.Failed, ChangeResult.Failed, ChangeResult.Failed);
        var started = 0;

        var result = controller.HandOver(() => { started++; return true; }, retries: 3);

        Assert.False(result.HandedOver);
        Assert.Equal(dota.Handle, Assert.Single(result.NotRestored).Window);
        Assert.Equal(0, started);
        // Still this copy's: borderless, centred, blacked out behind, as before the attempt.
        AssertRestyledWithBackdrop(dota);
        Assert.Empty(controller.Stop());
        AssertUntouched(dota, DotaOriginal);
    }

    [Fact]
    public void ARestoreThatSucceedsOnARetryHandsOver()
    {
        var controller = StartController();
        var dota = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600), left: 50, top: 60);
        _desktop.FailNextChanges(dota, ChangeResult.Failed, ChangeResult.Failed);
        var retries = 0;

        var result = controller.HandOver(() => true, retries: 3, beforeRetry: () => retries++);

        Assert.True(result.HandedOver);
        Assert.Equal(2, retries);
        AssertUntouched(dota, DotaOriginal);
    }

    [Fact]
    public void TheCopyTakingOverStartsOnlyAfterEveryGameIsBackSoQuittingItPutsThemBack()
    {
        var controller = StartController();
        var dota = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600), left: 50, top: 60);
        _desktop.OpenWindowed(_desktop.StartProcess(Novel, elevated: true), new Size(800, 600));
        _desktop.FailNextChanges(dota, ChangeResult.Failed);
        Assert.False(controller.HandOver(() => true).HandedOver);

        BackdropController? elevated = null;
        var result = controller.HandOver(() =>
        {
            // The games are back when the replacement starts.
            AssertUntouched(dota, DotaOriginal);
            elevated = new BackdropController(_desktop, new GameList(_games));
            return true;
        });
        controller.Stop(); // this copy quits
        elevated!.Start();

        Assert.True(result.HandedOver);
        AssertRestyledWithBackdrop(dota);
        Assert.Empty(elevated.Stop());
        AssertUntouched(dota, DotaOriginal);
    }

    [Fact]
    public void AReplacementThatDoesNotStartLeavesThisCopyRunningWithItsGamesChangedAgain()
    {
        var controller = StartController();
        var dota = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600), left: 50, top: 60);

        var result = controller.HandOver(() =>
        {
            AssertUntouched(dota, DotaOriginal);
            return false; // the UAC prompt was declined
        });

        Assert.False(result.HandedOver);
        Assert.Empty(result.NotRestored);
        AssertRestyledWithBackdrop(dota);
        _desktop.UserActivates(dota); // events are handled again
        Assert.Empty(controller.Stop());
        AssertUntouched(dota, DotaOriginal);
    }

    [Fact]
    public void AGameWhoseUnmarkFailedIsUnmarkedAndChangedAgainWhenThisCopyCarriesOn()
    {
        var controller = StartController();
        var dota = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600), left: 50, top: 60);
        _desktop.FailNextMarks(dota);

        var result = controller.HandOver(() => true);

        Assert.False(result.HandedOver);
        AssertRestyledWithBackdrop(dota);
        Assert.Empty(controller.Stop());
        AssertUntouched(dota, DotaOriginal);
        Assert.False(dota.IsMarkedFullscreen);
    }

    [Fact]
    public void AGameWhoseUnmarkFailsThroughoutIsChangedAgainAndBlackedOutWhenThisCopyCarriesOn()
    {
        var controller = StartController();
        var dota = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600), left: 50, top: 60);
        // The shell refuses the unmark on Stop, its three retries and Start, and the mark that follows.
        _desktop.FailNextMarks(dota, 6);

        var result = controller.HandOver(() => true, retries: 3);

        Assert.False(result.HandedOver);
        Assert.False(dota.HasBorder);
        Assert.Equal(new Rect(560, 240, 1360, 840), dota.Outer);
        Assert.Single(_desktop.VisibleBackdropsOn(FakeWindowSystem.Primary));
        // The shell has recovered: the game is marked again when it comes to the front, and its
        // backdrop follows it through a minimise.
        _desktop.UserActivates(dota);
        _desktop.Minimise(dota);
        _desktop.Restore(dota);
        AssertRestyledWithBackdrop(dota);
        Assert.Empty(controller.Stop());
        AssertUntouched(dota, DotaOriginal);
        Assert.False(dota.IsMarkedFullscreen);
    }

    [Fact]
    public void AGameHalfPutBackGetsItsWholeFrameAgainWhenThisCopyCarriesOn()
    {
        var controller = StartController();
        var dota = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600), left: 50, top: 60);
        // Each restore gives back the title bar but not the outer rectangle.
        _desktop.FailNextChanges(dota, ChangeResult.PartlyChanged, ChangeResult.PartlyChanged, ChangeResult.PartlyChanged, ChangeResult.PartlyChanged);

        var result = controller.HandOver(() => true, retries: 3);

        Assert.False(result.HandedOver);
        AssertRestyledWithBackdrop(dota);
        Assert.Equal(new Size(800, 600), dota.Client.Size);
        Assert.Empty(controller.Stop());
        AssertUntouched(dota, DotaOriginal);
    }

    [Fact]
    public void AGameLeftMinimisedByAFailedHandOverIsChangedAgainWhenItIsRestored()
    {
        var controller = StartController();
        var dota = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600), left: 50, top: 60);
        // Its frame comes back but the unmark fails on Stop, the retry and Start; the user
        // minimises the game meanwhile, so carrying on can't change it yet.
        _desktop.FailNextMarks(dota, 3);

        var result = controller.HandOver(() => true, retries: 1, beforeRetry: () => _desktop.Minimise(dota));

        Assert.False(result.HandedOver);
        _desktop.Restore(dota);
        AssertRestyledWithBackdrop(dota);
        Assert.Empty(controller.Stop());
        AssertUntouched(dota, DotaOriginal);
        Assert.False(dota.IsMarkedFullscreen);
    }

    [Fact]
    public void TheAdministratorNoticeIsNotRaisedAgainWhenThisCopyCarriesOn()
    {
        var controller = StartController();
        var notices = 0;
        controller.GameRunsAsAdministrator += _ => notices++;
        _desktop.OpenWindowed(_desktop.StartProcess(Novel, elevated: true), new Size(800, 600));

        controller.HandOver(() => false);

        Assert.Equal(1, notices);
    }

    // A hotkey toggle-off that put the frame back but couldn't unmark leaves a restyled record
    // without a backdrop too, before any Stop. The user turned that game off: a failed hand-over
    // must not change it again, as it does a game the hand-over's own Stop left part-way.
    [Fact]
    public void AGameToggledOffBeforeAFailedHandOverStaysOff()
    {
        var controller = StartController();
        var dota = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600), left: 50, top: 60);
        // The toggle's unmark, then the hand-over's Stop and its three retries.
        _desktop.FailNextMarks(dota, 5);
        controller.ToggleBackdrop();

        var result = controller.HandOver(() => true, retries: 3);
        _desktop.Raise(WindowEventKind.Foreground, dota);

        Assert.False(result.HandedOver);
        AssertUntouched(dota, DotaOriginal);
        Assert.Empty(_desktop.VisibleBackdropsOn(FakeWindowSystem.Primary));
    }
}
