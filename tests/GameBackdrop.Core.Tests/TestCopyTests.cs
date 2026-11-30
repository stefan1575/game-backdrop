using GameBackdrop.Core.Settings;

namespace GameBackdrop.Core.Tests;

public sealed class TestCopyTests
{
    private const string Settings = @"C:\Temp\game-backdrop-test-copy\settings.json";
    private static readonly TestCopy Copy = TestCopy.For(Settings) ?? throw new InvalidOperationException("No test copy.");

    [Fact]
    public void ACopyWithoutItsOwnSettingsFileIsTheRealCopy() => Assert.Null(TestCopy.For(null));

    [Fact]
    public void ATestCopyIsNamedByItsSettingsFolder()
    {
        Assert.Equal(Settings, Copy.SettingsFile);
        Assert.Equal(@"C:\Temp\game-backdrop-test-copy", Copy.Folder);
    }

    [Theory]
    [InlineData(0, false, "Game Backdrop: no games")]
    [InlineData(1, false, "Game Backdrop: 1 game")]
    [InlineData(3, false, "Game Backdrop: 3 games")]
    [InlineData(0, true, "Game Backdrop (administrator): no games")]
    [InlineData(1, true, "Game Backdrop (administrator): 1 game")]
    [InlineData(3, true, "Game Backdrop (administrator): 3 games")]
    public void TheRealCopysTrayTextNamesHowManyGamesAreListed(int games, bool elevated, string expected) =>
        Assert.Equal(expected, TestCopy.TrayText(null, elevated, games));

    [Theory]
    [InlineData(0, false, "TEST COPY of Game Backdrop: no games\n")]
    [InlineData(1, false, "TEST COPY of Game Backdrop: 1 game\n")]
    [InlineData(12, false, "TEST COPY of Game Backdrop: 12 games\n")]
    [InlineData(0, true, "TEST COPY of Game Backdrop (administrator): no games\n")]
    [InlineData(1, true, "TEST COPY of Game Backdrop (administrator): 1 game\n")]
    [InlineData(12, true, "TEST COPY of Game Backdrop (administrator): 12 games\n")]
    public void ATestCopysTrayTextNamesTheCountThenItsFolder(int games, bool elevated, string head)
    {
        var text = TestCopy.TrayText(Copy, elevated, games);

        Assert.Equal(head + @"C:\Temp\game-backdrop-test-copy", text);
        Assert.True(text.Length <= TestCopy.TrayTextLimit);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADeepFolderIsCutAtItsStartToFitTheTrayAndKeepsTheCount(bool elevated)
    {
        var folder = @"C:\" + new string('x', 300) + @"\scratch-folder";
        var copy = TestCopy.For(folder + @"\settings.json") ?? throw new InvalidOperationException("No test copy.");

        var text = TestCopy.TrayText(copy, elevated, games: 1000);

        Assert.Equal(TestCopy.TrayTextLimit, text.Length);
        Assert.StartsWith("TEST COPY", text, StringComparison.Ordinal);
        Assert.Contains(": 1000 games\n…", text, StringComparison.Ordinal);
        Assert.EndsWith(@"\scratch-folder", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AFolderThatJustFitsIsNotCut()
    {
        var head = TestCopy.TrayText(Copy, elevated: false, games: 2)[..^Copy.Folder.Length];
        var folder = @"C:\" + new string('y', TestCopy.TrayTextLimit - head.Length - 3);
        var copy = TestCopy.For(folder + @"\settings.json") ?? throw new InvalidOperationException("No test copy.");

        var text = TestCopy.TrayText(copy, elevated: false, games: 2);

        Assert.Equal(head + folder, text);
        Assert.Equal(TestCopy.TrayTextLimit, text.Length);
    }

    [Fact]
    public void ATestCopysMenuStartsWithTESTCOPYAndItsFolder() =>
        Assert.Equal(@"TEST COPY: C:\Temp\game-backdrop-test-copy", Copy.MenuLabel);
}
