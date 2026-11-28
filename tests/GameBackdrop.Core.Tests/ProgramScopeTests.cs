using System.Diagnostics;
using GameBackdrop.Core.Games;

namespace GameBackdrop.Core.Tests;

/// <summary>A test copy acts only on programs under its settings folder; the real copy on any.</summary>
public sealed class ProgramScopeTests : IDisposable
{
    private const string Folder = @"C:\Temp\game-backdrop-test-copy";
    private static readonly ProgramScope Scratch = ProgramScope.Under(Folder);

    private readonly string _real = Path.Combine(Path.GetTempPath(), "GameBackdropTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_real)) Directory.Delete(_real, recursive: true);
    }

    [Theory]
    [InlineData(@"C:\Temp\game-backdrop-test-copy\TestWindow.exe")]
    [InlineData(@"C:\Temp\game-backdrop-test-copy\game\bin\TestWindow.exe")]
    [InlineData(@"c:\temp\GAME-BACKDROP-TEST-COPY\game\TestWindow.exe")] // Windows paths ignore case
    [InlineData(@"C:/Temp/game-backdrop-test-copy/game/TestWindow.exe")]
    [InlineData(@"C:\Temp\game-backdrop-test-copy\a\..\b\TestWindow.exe")] // .. that stays inside
    [InlineData(@"  C:\Temp\game-backdrop-test-copy\TestWindow.exe  ")]
    public void AProgramUnderTheFolderIsInScope(string exe) => Assert.True(Scratch.Allows(exe));

    [Theory]
    [InlineData(@"C:\Games\dota 2 beta\game\bin\win64\dota2.exe")] // a real game
    [InlineData(@"C:\Temp\game-backdrop-test-copy-other\TestWindow.exe")] // a sibling whose name starts the same
    [InlineData(@"C:\Temp\game-backdrop-test-copyTestWindow.exe")]
    [InlineData(@"C:\Temp\TestWindow.exe")] // its parent
    [InlineData(@"C:\Temp\game-backdrop-test-copy")] // the folder itself
    [InlineData(@"C:\Temp\game-backdrop-test-copy\..\dota2.exe")] // .. that leaves it
    [InlineData(@"C:\Temp\game-backdrop-test-copy\game\..\..\Games\dota2.exe")]
    [InlineData(@"game-backdrop-test-copy\TestWindow.exe")] // relative: not resolved against the current folder
    [InlineData(@"..\TestWindow.exe")]
    [InlineData(@"\Temp\game-backdrop-test-copy\TestWindow.exe")] // rooted, but on whichever drive is current
    [InlineData(@"D:\Temp\game-backdrop-test-copy\TestWindow.exe")] // the same folder on another drive
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void AProgramAnywhereElseIsOutOfScope(string? exe) => Assert.False(Scratch.Allows(exe));

    [Theory]
    [InlineData(@"C:\Games\dota 2 beta\game\bin\win64\dota2.exe")]
    [InlineData(@"C:\Temp\game-backdrop-test-copy\TestWindow.exe")]
    public void TheRealCopyActsOnAnyProgram(string exe) => Assert.True(ProgramScope.Any.Allows(exe));

    [Fact]
    public void AFolderGivenWithATrailingSeparatorOrDotDotsIsTheSameFolder()
    {
        var scope = ProgramScope.Under(@"C:\Temp\x\..\game-backdrop-test-copy\");

        Assert.True(scope.Allows(@"C:\Temp\game-backdrop-test-copy\TestWindow.exe"));
        Assert.False(scope.Allows(@"C:\Temp\game-backdrop-test-copy-other\TestWindow.exe"));
        Assert.False(scope.Allows(@"C:\Temp\x\TestWindow.exe"));
    }

    [Theory]
    [InlineData(@"relative\folder")]
    [InlineData("")]
    public void AScopeNeedsAFullFolderPath(string folder) =>
        _ = Assert.ThrowsAny<ArgumentException>(() => ProgramScope.Under(folder));

    [Fact]
    public void AProgramReachedThroughAJunctionInsideTheFolderIsOutOfScope()
    {
        // A junction under the scratch folder could lead to a real game's folder.
        var scratch = Directory.CreateDirectory(Path.Combine(_real, "scratch")).FullName;
        var games = Directory.CreateDirectory(Path.Combine(_real, "games")).FullName;
        File.WriteAllBytes(Path.Combine(games, "game.exe"), []);
        _ = Directory.CreateDirectory(Path.Combine(scratch, "fixture"));
        File.WriteAllBytes(Path.Combine(scratch, "fixture", "TestWindow.exe"), []);
        var junction = Path.Combine(scratch, "linked");
        MakeJunction(junction, games);

        var scope = ProgramScope.Under(scratch);

        Assert.False(scope.Allows(Path.Combine(junction, "game.exe")));
        Assert.True(scope.Allows(Path.Combine(scratch, "fixture", "TestWindow.exe")));
    }

    [Fact]
    public void AScopeFolderReachedThroughAJunctionStillHoldsItsOwnPrograms()
    {
        // Only links below the folder count: the folder's own path may pass through one (a temp folder may).
        var target = Directory.CreateDirectory(Path.Combine(_real, "target")).FullName;
        File.WriteAllBytes(Path.Combine(target, "TestWindow.exe"), []);
        var linked = Path.Combine(_real, "linked");
        MakeJunction(linked, target);

        Assert.True(ProgramScope.Under(linked).Allows(Path.Combine(linked, "TestWindow.exe")));
    }

    [Fact]
    public void TheChooserOffersOnlyProgramsUnderTheFolderAndNoneThroughAJunction()
    {
        var scratch = Directory.CreateDirectory(Path.Combine(_real, "scratch")).FullName;
        var games = Directory.CreateDirectory(Path.Combine(_real, "games")).FullName;
        File.WriteAllBytes(Path.Combine(games, "game.exe"), []);
        _ = Directory.CreateDirectory(Path.Combine(scratch, "fixture"));
        var testWindow = Path.Combine(scratch, "fixture", "TestWindow.exe");
        File.WriteAllBytes(testWindow, []);
        File.WriteAllBytes(Path.Combine(scratch, "notes.txt"), []);
        MakeJunction(Path.Combine(scratch, "linked"), games);

        Assert.Equal([testWindow], ProgramScope.Under(scratch).ProgramsInFolder());
        Assert.Empty(ProgramScope.Any.ProgramsInFolder());
    }

    private static void MakeJunction(string at, string target)
    {
        // A junction needs no privilege, unlike a symbolic link, and .NET makes only symbolic links.
        var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (var arg in new[] { "/c", "mklink", "/J", at, target }) start.ArgumentList.Add(arg);
        using var mklink = Process.Start(start) ?? throw new InvalidOperationException("mklink didn't start.");
        mklink.WaitForExit();
        Assert.True(mklink.ExitCode == 0 && Directory.Exists(at), "couldn't make the junction");
        Assert.True(new DirectoryInfo(at).Attributes.HasFlag(FileAttributes.ReparsePoint));
    }
}
