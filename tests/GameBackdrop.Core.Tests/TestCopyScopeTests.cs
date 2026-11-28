using GameBackdrop.Core.Controller;
using GameBackdrop.Core.Geometry;
using GameBackdrop.Core.Settings;

namespace GameBackdrop.Core.Tests;

/// <summary>
/// A test copy acts on and shows only programs inside its settings folder, whatever its list
/// holds; the real copy (no <c>--settings</c>) is as it was.
/// </summary>
public sealed class TestCopyScopeTests : IDisposable
{
    private const string Dota = @"C:\Games\dota 2 beta\game\bin\win64\dota2.exe";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "GameBackdropTests", Guid.NewGuid().ToString("N"));
    private readonly FakeWindowSystem _desktop = new();

    private string SettingsFile => Path.Combine(_folder, "settings.json");
    private string Scratch => Path.Combine(_folder, "TestWindow.exe");
    private string Sibling => _folder + "-real" + @"\TestWindow.exe";

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    /// <summary>A list as the settings file holds it (written by hand, or copied from elsewhere).</summary>
    private GameListModel List(bool testCopy, params string[] exes)
    {
        var store = new SettingsStore(SettingsFile);
        store.Save(new AppSettings { Games = [.. exes.Select(e => new GameEntry { ExePath = e })] });
        return GameListModel.Load(store, TestCopy.ScopeOf(testCopy ? TestCopy.For(SettingsFile) : null));
    }

    private FakeWindow Open(string exe) => _desktop.OpenWindowed(_desktop.StartProcess(exe), new Size(800, 600));

    private static void AssertUntouched(FakeWindow window)
    {
        Assert.True(window.HasBorder);
        Assert.Empty(window.PortChanges);
    }

    [Fact]
    public void AProgramOutsideTheFolderIsNeverRestyledMovedOrderedOrBackdropped()
    {
        var controller = new BackdropController(_desktop, List(true, Dota, Sibling, Scratch).ToGameList());
        controller.Start();

        var real = Open(Dota);
        var sibling = Open(Sibling);
        _desktop.UserActivates(real);
        controller.ToggleBackdrop();
        controller.ToggleBackdrop();
        var scratch = Open(Scratch);

        AssertUntouched(real);
        AssertUntouched(sibling);
        Assert.DoesNotContain(_desktop.Calls, c => c.On == real.Handle && c.Call != PortCall.Describe);
        // The scratch program, on the same list, is handled as any game is.
        Assert.False(scratch.HasBorder);
        _ = Assert.Single(_desktop.Backdrops);
    }

    [Fact]
    public void AProgramOutsideTheFolderAlreadyRunningAtStartOrListedLaterIsLeftAlone()
    {
        var real = Open(Dota);
        var controller = new BackdropController(_desktop, List(true, Dota).ToGameList());
        controller.Start();
        controller.UpdateGames(List(true, Dota.ToUpperInvariant(), Dota).ToGameList());

        AssertUntouched(real);
        Assert.Empty(_desktop.Backdrops);
    }

    [Fact]
    public void TheRealCopyStillHandlesAnyListedProgram()
    {
        new BackdropController(_desktop, List(false, Dota).ToGameList()).Start();

        var real = Open(Dota);

        Assert.False(real.HasBorder);
        _ = Assert.Single(_desktop.Backdrops);
    }

    [Fact]
    public void ATestCopyAddsOnlyProgramsInsideItsFolder()
    {
        var list = List(true);

        Assert.Equal(AddResult.OutsideScope, list.Add(Dota, "Dota 2"));
        Assert.Equal(AddResult.OutsideScope, list.Add(Sibling, null));
        Assert.Empty(list.Games);
        Assert.Empty(new SettingsStore(SettingsFile).Load().Settings.Games);

        Assert.Equal(AddResult.Added, list.Add(Scratch, null));
        Assert.Equal(Scratch, Assert.Single(list.Games).ExePath);
    }

    [Fact]
    public void TheRealCopyAddsAnyProgram() => Assert.Equal(AddResult.Added, List(false).Add(Dota, "Dota 2"));

    [Fact]
    public void ATestCopysPickerOffersOnlyUnlistedProgramsInsideItsFolder()
    {
        var other = Path.Combine(_folder, "sub", "Other.exe");
        var list = List(true, Scratch);

        Assert.False(list.Offers(Dota));
        Assert.False(list.Offers(Sibling));
        Assert.False(list.Offers(Scratch));
        Assert.True(list.Offers(other));
        Assert.True(List(false, Scratch).Offers(Dota));
        Assert.False(List(false, Scratch).Offers(Scratch));
    }

    [Fact]
    public void ARowOutsideTheFolderShowsNoPath()
    {
        var list = List(true, Dota, Scratch);

        Assert.Equal("outside the test folder", list.ProgramText(list.Games[0]));
        Assert.Equal(Scratch, list.ProgramText(list.Games[1]));
        var real = List(false, Dota);
        Assert.Equal(Dota, real.ProgramText(real.Games[0]));
    }

    [Fact]
    public void ARowOutsideTheFolderShowsNoNameAndItsRemoveQuestionNamesNothing()
    {
        // Add from open windows saves the window's title, which can hold a path.
        const string Title = @"report.docx - C:\Users\someone\Documents";
        var store = new SettingsStore(SettingsFile);
        store.Save(new AppSettings
        {
            Games = [new GameEntry { ExePath = Dota, DisplayName = Title }, new GameEntry { ExePath = Scratch, DisplayName = "Scratch" }],
        });
        var list = GameListModel.Load(store, TestCopy.ScopeOf(TestCopy.For(SettingsFile)));

        Assert.Equal("outside the test folder", list.NameText(list.Games[0]));
        Assert.Equal("Scratch", list.NameText(list.Games[1]));
        var question = list.RemoveQuestion(Dota);
        Assert.DoesNotContain("Documents", question, StringComparison.Ordinal);
        Assert.DoesNotContain("dota", question, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("outside the test folder", question, StringComparison.Ordinal);
        Assert.Contains("Scratch", list.RemoveQuestion(Scratch), StringComparison.Ordinal);

        var real = GameListModel.Load(store);
        Assert.Equal(Title, real.NameText(real.Games[0]));
        Assert.Contains(Title, real.RemoveQuestion(Dota), StringComparison.Ordinal);
    }

    [Fact]
    public void ATestCopysListChangesWriteOnlyItsOwnSettingsFile()
    {
        var list = List(true);

        _ = list.Add(Scratch, null);
        _ = list.SetEnabled(Scratch, enabled: false);

        Assert.Equal([SettingsFile], Directory.GetFileSystemEntries(_folder));
        Assert.False(Assert.Single(new SettingsStore(SettingsFile).Load().Settings.Games).Enabled);
    }
}
