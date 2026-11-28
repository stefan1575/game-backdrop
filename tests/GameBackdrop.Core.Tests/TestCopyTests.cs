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

    private const string RealSettings = @"C:\Users\Someone\AppData\Roaming\GameBackdrop\settings.json";
    private const string RealStartup = @"C:\Users\Someone\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup";

    private const string Temp = @"C:\Temp";

    /// <summary>Paths lead where they say, but for the given pairs; the given paths are links.</summary>
    private sealed class Places(Func<string, string, bool>? leads = null, params string[] links) : IFilePlaces
    {
        public bool Same(string first, string second) =>
            string.Equals(Path.TrimEndingDirectorySeparator(first), Path.TrimEndingDirectorySeparator(second), StringComparison.OrdinalIgnoreCase)
            || (leads?.Invoke(first, second) ?? false);

        public bool IsLink(string path) => links.Contains(Path.TrimEndingDirectorySeparator(path), StringComparer.OrdinalIgnoreCase);
    }

    private static readonly Places NothingLinked = new();

    [Fact]
    public void ATestCopyOfItsOwnFolderMayStart() =>
        Assert.Null(Copy.RefusalGiven(RealSettings, RealStartup, Temp, NothingLinked));

    [Theory]
    [InlineData(RealSettings)]
    [InlineData(@"c:\users\someone\appdata\roaming\GAMEBACKDROP\settings.json")]
    [InlineData(@"C:\Users\Someone\AppData\Roaming\GameBackdrop\x\..\settings.json")]
    [InlineData(@"C:\Users\Someone\AppData\Roaming\GameBackdrop\other.json")] // its folder: the real copy's corrupt copies sit there
    public void ATestCopyOfTheRealSettingsFileOrFolderIsRefused(string settings) =>
        Assert.NotNull(TestCopy.For(settings)?.RefusalGiven(RealSettings, RealStartup, Temp, NothingLinked));

    [Fact]
    public void ATestCopyWhoseStartupFolderIsTheRealOneIsRefused() =>
        Assert.NotNull(TestCopy.For(@"C:\Users\Someone\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\settings.json")
            ?.RefusalGiven(RealSettings, RealStartup, Temp, NothingLinked));

    [Theory]
    [InlineData(RealSettings)]
    [InlineData(@"C:\Users\Someone\AppData\Roaming\GameBackdrop")]
    [InlineData(RealStartup)]
    public void ATestCopyThatLeadsToARealPlaceIsRefused(string realPlace)
    {
        // Through a junction, a symbolic link, a short name or a hard link: the Win32 side says where a path leads.
        bool LeadsThere(string mine, string real) => string.Equals(real, realPlace, StringComparison.OrdinalIgnoreCase);

        Assert.NotNull(Copy.RefusalGiven(RealSettings, RealStartup, Temp, new Places(LeadsThere)));
    }

    [Fact]
    public void ATestCopyWhoseSettingsFileIsTheRealShortcutIsRefused()
    {
        // Named in another folder of temp, but leading to the real shortcut.
        static bool LeadsThere(string mine, string real) => real.EndsWith(@"Startup\Game Backdrop.lnk", StringComparison.OrdinalIgnoreCase);

        Assert.NotNull(Copy.RefusalGiven(RealSettings, RealStartup, Temp, new Places(LeadsThere)));
        Assert.NotNull(TestCopy.For(RealStartup + @"\Game Backdrop.lnk")?.RefusalGiven(RealSettings, RealStartup, Temp, NothingLinked));
    }

    [Theory]
    [InlineData(@"D:\SteamLibrary\steamapps\common\settings.json")] // a game library
    [InlineData(@"C:\Temp\settings.json")] // temp itself: anything at all is in it
    [InlineData(@"C:\Tempest\copy\settings.json")] // a sibling whose name starts the same
    public void ATestCopyOutsideAFolderOfItsOwnBelowTempIsRefused(string settings) =>
        Assert.NotNull(TestCopy.For(settings)?.RefusalGiven(RealSettings, RealStartup, Temp, NothingLinked));

    [Theory]
    [InlineData(@"C:\Temp\game-backdrop-test-copy")]
    [InlineData(@"C:\Temp\game-backdrop-test-copy\")]
    public void ATestCopyReachedThroughALinkBelowTempIsRefused(string link) =>
        Assert.NotNull(Copy.RefusalGiven(RealSettings, RealStartup, Temp, new Places(null, Path.TrimEndingDirectorySeparator(link))));

    [Fact]
    public void ATestCopyBelowALinkedFolderInTempIsRefused() =>
        Assert.NotNull(TestCopy.For(@"C:\Temp\linked\copy\settings.json")
            ?.RefusalGiven(RealSettings, RealStartup, Temp, new Places(null, @"C:\Temp\linked")));

    [Fact]
    public void TempNamedAnotherWayStillHoldsATestCopy()
    {
        // A short 8.3 name for temp, say: the same folder by identity.
        static bool ShortName(string mine, string real) =>
            string.Equals(mine, Temp, StringComparison.OrdinalIgnoreCase) && string.Equals(real, @"C:\TEMP~1", StringComparison.OrdinalIgnoreCase);

        Assert.Null(Copy.RefusalGiven(RealSettings, RealStartup, @"C:\TEMP~1", new Places(ShortName)));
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
