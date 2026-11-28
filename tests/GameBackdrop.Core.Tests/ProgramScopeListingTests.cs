using GameBackdrop.Core.Games;

namespace GameBackdrop.Core.Tests;

/// <summary>
/// A test copy's Browse lists the programs inside its folder from here, read-only, in a menu instead of
/// opening Windows' file dialog, whose shell view could rename or move real files.
/// </summary>
public sealed class ProgramScopeListingTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "GameBackdropTests", Guid.NewGuid().ToString("N"));

    /// <summary>A fresh, empty folder for each test.</summary>
    public ProgramScopeListingTests() => _ = Directory.CreateDirectory(_folder);

    /// <summary>Delete the folders the test made.</summary>
    public void Dispose()
    {
        Directory.Delete(_folder, recursive: true);
        if (Directory.Exists(_folder + "-real")) Directory.Delete(_folder + "-real", recursive: true);
    }

    private string Make(string relative)
    {
        var path = Path.Combine(_folder, relative);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(path) ?? _folder);
        File.WriteAllText(path, "");
        return path;
    }

    /// <summary>Programs in the folder and below it are listed; other files and a sibling folder's programs aren't.</summary>
    [Fact]
    public void ItListsTheProgramsInsideTheFolderAndItsSubfoldersOnly()
    {
        var testWindow = Make("TestWindow.exe");
        var app = Make(@"app\GameBackdrop.exe");
        _ = Make("settings.json");
        _ = Directory.CreateDirectory(_folder + "-real");
        File.WriteAllText(Path.Combine(_folder + "-real", "dota2.exe"), "");

        var programs = ProgramScope.Inside(_folder).ProgramsInFolder();

        Assert.Equal([app, testWindow], programs.Order(StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>A program is shown by its path inside the folder, not its full path.</summary>
    [Fact]
    public void ItNamesEachProgramByItsPathInsideTheFolder()
    {
        var scope = ProgramScope.Inside(_folder);
        Assert.Equal(@"app\GameBackdrop.exe", scope.ShownPath(Path.Combine(_folder, @"app\GameBackdrop.exe")));
    }

    /// <summary>The real copy keeps Windows' file dialog, so it has nothing to list.</summary>
    [Fact]
    public void TheRealCopyHasNoFolderToList() => Assert.Empty(ProgramScope.Any.ProgramsInFolder());

    /// <summary>A folder that isn't there lists nothing rather than failing.</summary>
    [Fact]
    public void AMissingFolderListsNothing() =>
        Assert.Empty(ProgramScope.Inside(Path.Combine(_folder, "gone")).ProgramsInFolder());
}
