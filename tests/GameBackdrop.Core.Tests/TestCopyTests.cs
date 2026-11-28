using GameBackdrop.Core.Settings;

namespace GameBackdrop.Core.Tests;

public sealed class TestCopyTests
{
    private const string Settings = @"C:\Temp\game-backdrop-safe-run\settings.json";

    [Theory]
    [InlineData(@"C:\Temp\game-backdrop-safe-run\fixture\TestWindow.exe")]
    [InlineData(@"c:\temp\GAME-BACKDROP-SAFE-RUN\game\TestWindow.exe")]
    public void ATestCopyOffersProgramsUnderItsSettingsFolder(string exe)
        => Assert.True(TestCopy.Offers(Settings, exe));

    [Theory]
    [InlineData(@"C:\Program Files\Mozilla Firefox\firefox.exe")] // a real window, perhaps pinned to every desktop
    [InlineData(@"C:\Temp\game-backdrop-safe-run-other\TestWindow.exe")] // a sibling folder whose name starts the same
    [InlineData(@"C:\Temp\TestWindow.exe")]
    [InlineData("")]
    public void ATestCopyOffersNoProgramOutsideItsSettingsFolder(string exe)
        => Assert.False(TestCopy.Offers(Settings, exe));

    [Fact]
    public void TheRealCopyOffersEveryProgram()
        => Assert.True(TestCopy.Offers(null, @"C:\Program Files\Mozilla Firefox\firefox.exe"));

    [Fact]
    public void TheRealCopyKeepsItsTrayText()
    {
        Assert.Equal("Game Backdrop", TestCopy.TrayText(null, elevated: false));
        Assert.Equal("Game Backdrop (administrator)", TestCopy.TrayText(null, elevated: true));
    }

    [Fact]
    public void ATestCopySaysSoInItsTrayTextAndNamesItsSettingsFolder()
    {
        var text = TestCopy.TrayText(Settings, elevated: false);
        Assert.StartsWith("TEST COPY", text, StringComparison.Ordinal);
        Assert.Contains("game-backdrop-safe-run", text, StringComparison.Ordinal);
        Assert.Contains("administrator", TestCopy.TrayText(Settings, elevated: true), StringComparison.Ordinal);
    }

    [Fact]
    public void ATestCopyTrayTextFitsTheTray()
    {
        var deep = @"C:\" + new string('x', 300) + @"\settings.json";
        Assert.True(TestCopy.TrayText(deep, elevated: true).Length <= TestCopy.TrayTextLimit);
    }
}
