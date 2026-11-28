using GameBackdrop.Core.Controller;
using GameBackdrop.Core.Geometry;
using GameBackdrop.Core.Settings;

namespace GameBackdrop.Core.Tests;

/// <summary>
/// A test copy's controller never acts on a window whose exe is outside its settings folder,
/// whatever put that exe on its list: a hand-edited file, a list from before, a list change.
/// </summary>
public sealed class TestCopyControllerTests : IDisposable
{
    private const string Dota = @"C:\Games\dota 2 beta\game\bin\win64\dota2.exe";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "GameBackdropTests", Guid.NewGuid().ToString("N"));
    private readonly FakeWindowSystem _desktop = new();

    private string SettingsFile => Path.Combine(_folder, "settings.json");
    private string Fixture => Path.Combine(_folder, "fixture", "TestWindow.exe");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    /// <summary>The test copy's list, as its settings file holds it (written by hand, or by a copy from before).</summary>
    private GameListModel TestCopyList(params string[] exes)
    {
        var store = new SettingsStore(SettingsFile);
        store.Save(new AppSettings { Games = [.. exes.Select(e => new GameEntry { ExePath = e })] });
        return GameListModel.Load(store, TestCopy.ProgramsOf(TestCopy.For(SettingsFile)));
    }

    private static void AssertUntouched(FakeWindow window)
    {
        Assert.True(window.HasBorder);
        Assert.Empty(window.PortChanges);
    }

    [Fact]
    public void ARealGameOnATestCopyListIsNeverRestyledMovedOrBackdropped()
    {
        var controller = new BackdropController(_desktop, TestCopyList(Dota, Fixture).ToGameList());
        controller.Start();

        var real = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600));
        var fixture = _desktop.OpenWindowed(_desktop.StartProcess(Fixture), new Size(800, 600));

        AssertUntouched(real);
        Assert.DoesNotContain(_desktop.FrameChanges, c => c.Window == real.Handle);
        Assert.DoesNotContain(controller.TrackedWindows, t => t.Window == real.Handle);
        // The scratch game, on the same list, is handled as any game is.
        Assert.False(fixture.HasBorder);
        _ = Assert.Single(_desktop.Backdrops);
    }

    [Fact]
    public void ARealGameAlreadyRunningWhenATestCopyStartsIsLeftAlone()
    {
        var real = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600));

        new BackdropController(_desktop, TestCopyList(Dota).ToGameList()).Start();

        AssertUntouched(real);
        Assert.Empty(_desktop.Backdrops);
    }

    [Fact]
    public void ARealGameReachingATestCopyListByAListChangeIsLeftAlone()
    {
        var real = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600));
        var list = TestCopyList();
        var controller = new BackdropController(_desktop, list.ToGameList());
        controller.Start();

        // A settings file changed by hand since: the next list the model gives keeps its scope.
        controller.UpdateGames(TestCopyList(Dota).ToGameList());

        AssertUntouched(real);
        Assert.Empty(_desktop.Backdrops);
    }

    [Fact]
    public void TheHotkeyOfATestCopyDoesNothingToARealGameInFront()
    {
        var controller = new BackdropController(_desktop, TestCopyList(Dota).ToGameList());
        controller.Start();
        var real = _desktop.OpenWindowed(_desktop.StartProcess(Dota), new Size(800, 600));
        _desktop.UserActivates(real);
        real.PortChanges.Clear();

        controller.ToggleBackdrop();
        controller.ToggleBackdrop();

        AssertUntouched(real);
        Assert.Empty(_desktop.Backdrops);
    }

    [Fact]
    public void ATestCopyRefusesToAddAProgramOutsideItsFolderAndSavesNothing()
    {
        var list = TestCopyList();

        Assert.Equal(AddResult.OutsideScope, list.Add(Dota, "Dota 2"));
        Assert.Equal(AddResult.OutsideScope, list.Add(Path.Combine(_folder + "-other", "TestWindow.exe"), null));

        Assert.Empty(list.Games);
        Assert.Empty(new SettingsStore(SettingsFile).Load().Settings.Games);
    }

    [Fact]
    public void ATestCopyAddsAProgramFromItsFolder()
    {
        var list = TestCopyList();

        Assert.Equal(AddResult.Added, list.Add(Fixture, "Fixture"));

        Assert.Equal(Fixture, Assert.Single(new SettingsStore(SettingsFile).Load().Settings.Games).ExePath);
    }

    [Fact]
    public void TheRealCopyStillAddsAProgramFromAnywhere()
    {
        var list = GameListModel.Load(new SettingsStore(SettingsFile));

        Assert.Equal(AddResult.Added, list.Add(Dota, "Dota 2"));
    }
}
