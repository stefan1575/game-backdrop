using GameBackdrop.Core.Games;
using GameBackdrop.Core.Settings;

namespace GameBackdrop.Core.Tests;

/// <summary>A test copy's scope: the programs whose full exe path is inside its settings folder.</summary>
public sealed class ProgramScopeTests
{
    private static readonly ProgramScope Scope = ProgramScope.Inside(@"C:\Temp\gb-scratch");

    [Theory]
    [InlineData(@"C:\Temp\gb-scratch\TestWindow.exe")]
    [InlineData(@"C:\Temp\gb-scratch\app\GameBackdrop.exe")]
    [InlineData(@"c:\temp\GB-SCRATCH\testwindow.EXE")]
    [InlineData(@"C:/Temp/gb-scratch/TestWindow.exe")]
    [InlineData(@"C:\Temp\gb-scratch\app\..\TestWindow.exe")]
    [InlineData(@"C:\Temp\gb-scratch\.\TestWindow.exe")]
    public void AProgramInsideTheFolderIsInScope(string exe) => Assert.True(Scope.Allows(exe));

    [Theory]
    [InlineData(@"C:\Games\dota 2 beta\game\bin\win64\dota2.exe")]
    [InlineData(@"C:\Temp\gb-scratch-real\TestWindow.exe")]
    [InlineData(@"C:\Temp\gb-scratchTestWindow.exe")]
    [InlineData(@"C:\Temp\gb-scratch\..\dota2.exe")]
    [InlineData(@"C:\Temp\gb-scratch\app\..\..\dota2.exe")]
    [InlineData(@"C:\Temp\gb-scratch")]
    [InlineData(@"C:\Temp\gb-scratch\")]
    [InlineData(@"TestWindow.exe")]
    [InlineData(@"gb-scratch\TestWindow.exe")]
    [InlineData(@"..\gb-scratch\TestWindow.exe")]
    [InlineData(@"\Temp\gb-scratch\TestWindow.exe")]
    [InlineData(@"C:Temp\gb-scratch\TestWindow.exe")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void AProgramOutsideTheFolderIsOutOfScope(string? exe) => Assert.False(Scope.Allows(exe));

    [Fact]
    public void AFolderGivenWithATrailingSeparatorOrDotsIsTheSameFolder()
    {
        Assert.True(ProgramScope.Inside(@"C:\Temp\gb-scratch\").Allows(@"C:\Temp\gb-scratch\TestWindow.exe"));
        Assert.False(ProgramScope.Inside(@"C:\Temp\gb-scratch\").Allows(@"C:\Temp\gb-scratch-real\TestWindow.exe"));
        Assert.True(ProgramScope.Inside(@"C:\Temp\x\..\gb-scratch").Allows(@"C:\Temp\gb-scratch\TestWindow.exe"));
    }

    [Fact]
    public void AScopeNeedsAFullFolderPath()
    {
        _ = Assert.Throws<ArgumentException>(() => ProgramScope.Inside(@"gb-scratch"));
        _ = Assert.Throws<ArgumentException>(() => ProgramScope.Inside(" "));
    }

    [Theory]
    [InlineData(@"C:\Games\dota 2 beta\game\bin\win64\dota2.exe")]
    [InlineData(@"D:\VN\Novel\novel.exe")]
    public void TheRealCopyTakesEveryProgram(string exe)
    {
        Assert.True(ProgramScope.Any.Allows(exe));
        Assert.Null(ProgramScope.Any.Folder);
        Assert.Same(ProgramScope.Any, TestCopy.ScopeOf(null));
    }

    [Fact]
    public void ATestCopysScopeIsItsSettingsFolder()
    {
        var copy = TestCopy.For(@"C:\Temp\gb-scratch\settings.json") ?? throw new InvalidOperationException("No test copy.");

        Assert.Equal(@"C:\Temp\gb-scratch", TestCopy.ScopeOf(copy).Folder);
        Assert.True(copy.Scope.Allows(@"C:\Temp\gb-scratch\TestWindow.exe"));
        Assert.False(copy.Scope.Allows(@"C:\Games\dota 2 beta\game\bin\win64\dota2.exe"));
    }

    [Fact]
    public void TheMessagesNameNoProgram()
    {
        Assert.Equal("outside the test folder", ProgramScope.OutsideRowText);
        Assert.DoesNotContain(@"\", ProgramScope.RefusedMessage, StringComparison.Ordinal);
        Assert.DoesNotContain(".exe", ProgramScope.RefusedMessage, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(@"\", ProgramScope.NothingOpenMessage, StringComparison.Ordinal);
    }
}
