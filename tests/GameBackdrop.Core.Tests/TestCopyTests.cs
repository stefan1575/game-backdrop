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

    [Fact]
    public void TheRealCopyKeepsItsTrayText()
    {
        Assert.Equal("Game Backdrop", TestCopy.TrayText(null, elevated: false));
        Assert.Equal("Game Backdrop (administrator)", TestCopy.TrayText(null, elevated: true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATestCopysTrayTextStartsTESTCOPYAndNamesItsFolder(bool elevated)
    {
        var text = TestCopy.TrayText(Copy, elevated);

        Assert.StartsWith("TEST COPY", text, StringComparison.Ordinal);
        Assert.EndsWith(@"C:\Temp\game-backdrop-test-copy", text, StringComparison.Ordinal);
        Assert.Equal(elevated, text.Contains("administrator", StringComparison.Ordinal));
        Assert.True(text.Length <= TestCopy.TrayTextLimit);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADeepFolderIsCutAtItsStartToFitTheTray(bool elevated)
    {
        var folder = @"C:\" + new string('x', 300) + @"\scratch-folder";
        var copy = TestCopy.For(folder + @"\settings.json") ?? throw new InvalidOperationException("No test copy.");

        var text = TestCopy.TrayText(copy, elevated);

        Assert.Equal(TestCopy.TrayTextLimit, text.Length);
        Assert.StartsWith("TEST COPY", text, StringComparison.Ordinal);
        Assert.Contains("…", text, StringComparison.Ordinal);
        Assert.EndsWith(@"\scratch-folder", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AFolderThatJustFitsIsNotCut()
    {
        var head = TestCopy.TrayText(Copy, elevated: false)[..^Copy.Folder.Length];
        var folder = @"C:\" + new string('y', TestCopy.TrayTextLimit - head.Length - 3);
        var copy = TestCopy.For(folder + @"\settings.json") ?? throw new InvalidOperationException("No test copy.");

        var text = TestCopy.TrayText(copy, elevated: false);

        Assert.Equal(head + folder, text);
        Assert.Equal(TestCopy.TrayTextLimit, text.Length);
    }

    [Fact]
    public void ATestCopysMenuStartsWithTESTCOPYAndItsFolder() =>
        Assert.Equal(@"TEST COPY: C:\Temp\game-backdrop-test-copy", Copy.MenuLabel);
}
