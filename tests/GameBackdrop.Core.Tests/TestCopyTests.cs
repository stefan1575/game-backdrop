using GameBackdrop.Core.Games;
using GameBackdrop.Core.Settings;

namespace GameBackdrop.Core.Tests;

public sealed class TestCopyTests
{
    private const string Settings = @"C:\Temp\game-backdrop-test-copy\settings.json";
    private static readonly TestCopy Copy = TestCopy.For(Settings) ?? throw new InvalidOperationException("No test copy.");

    [Fact]
    public void ACopyWithoutItsOwnSettingsFileIsTheRealCopy()
    {
        Assert.Null(TestCopy.For(null));
        Assert.Same(ProgramScope.Any, TestCopy.ProgramsOf(null));
    }

    [Fact]
    public void ATestCopyActsOnlyOnProgramsUnderItsSettingsFolder()
    {
        var programs = TestCopy.ProgramsOf(Copy);

        Assert.Equal(@"C:\Temp\game-backdrop-test-copy", Copy.Folder);
        Assert.True(programs.Allows(@"C:\Temp\game-backdrop-test-copy\fixture\TestWindow.exe"));
        Assert.False(programs.Allows(@"C:\Games\dota 2 beta\game\bin\win64\dota2.exe"));
    }

    [Fact]
    public void ATestCopyKeepsItsStartAtLogonShortcutInItsOwnFolder() =>
        Assert.Equal(@"C:\Temp\game-backdrop-test-copy\Startup", Copy.StartupFolder);

    [Fact]
    public void TheRealCopyKeepsItsTrayText()
    {
        Assert.Equal("Game Backdrop", TestCopy.TrayText(null, elevated: false));
        Assert.Equal("Game Backdrop (administrator)", TestCopy.TrayText(null, elevated: true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATestCopyTrayTextStartsTESTCOPYAndNamesItsFolder(bool elevated)
    {
        var text = TestCopy.TrayText(Copy, elevated);

        Assert.StartsWith("TEST COPY", text, StringComparison.Ordinal);
        Assert.EndsWith(@"C:\Temp\game-backdrop-test-copy", text, StringComparison.Ordinal);
        Assert.Equal(elevated, text.Contains("administrator", StringComparison.Ordinal));
    }

    [Fact]
    public void ADeepFolderIsCutAtItsStartToFitTheTray()
    {
        var folder = @"C:\" + new string('x', 300) + @"\scratch-folder";
        var copy = TestCopy.For(folder + @"\settings.json") ?? throw new InvalidOperationException("No test copy.");

        var text = TestCopy.TrayText(copy, elevated: true);

        Assert.Equal(TestCopy.TrayTextLimit, text.Length);
        Assert.StartsWith("TEST COPY", text, StringComparison.Ordinal);
        Assert.EndsWith(@"\scratch-folder", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ATestCopyMenuStartsWithTESTCOPYAndItsFolder() =>
        Assert.Equal(@"TEST COPY: C:\Temp\game-backdrop-test-copy", Copy.MenuLabel);
}
