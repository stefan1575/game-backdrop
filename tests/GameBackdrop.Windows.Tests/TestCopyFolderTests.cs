using System.Diagnostics;
using GameBackdrop.Core.Settings;

namespace GameBackdrop.Windows.Tests;

/// <summary>
/// A test copy's folder on a real disk: it must be a scratch folder below temp, reached through no
/// junction, and once held it can't be swapped for one, and its store writes nowhere else.
/// </summary>
public sealed class TestCopyFolderTests : IDisposable
{
    private readonly string _scratch = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "GameBackdropTests", Guid.NewGuid().ToString("N"))).FullName;
    // Stands in for a game library or the real settings: a folder outside temp.
    private readonly string _outside = Directory.CreateDirectory(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameBackdropTests", Guid.NewGuid().ToString("N"))).FullName;

    private readonly string _realSettings;
    private readonly string _realStartup;

    public TestCopyFolderTests()
    {
        _realSettings = Path.Combine(Directory.CreateDirectory(Path.Combine(_outside, "GameBackdrop")).FullName, "settings.json");
        File.WriteAllText(_realSettings, "{\"games\":[]}");
        _realStartup = Directory.CreateDirectory(Path.Combine(_outside, "Startup")).FullName;
        File.WriteAllText(Path.Combine(_realStartup, StartupShortcut.FileName), "real shortcut");
    }

    public void Dispose()
    {
        // A recursive delete removes a junction without following it.
        foreach (var folder in new[] { _scratch, _outside })
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    private string? Refusal(string folder) => TestCopy.For(Path.Combine(folder, "settings.json"))
        ?.RefusalGiven(_realSettings, _realStartup, Path.GetTempPath(), FilePlaces.Instance);

    [Fact]
    public void AScratchFolderBelowTempMayHoldATestCopy() =>
        Assert.Null(Refusal(Directory.CreateDirectory(Path.Combine(_scratch, "copy")).FullName));

    [Fact]
    public void AFolderOutsideTempIsRefused() =>
        Assert.NotNull(Refusal(Directory.CreateDirectory(Path.Combine(_outside, "library")).FullName));

    [Fact]
    public void TempItselfIsRefused() => Assert.NotNull(Refusal(Path.GetTempPath()));

    [Fact]
    public void AJunctionInTempToAFolderOutsideIsRefused()
    {
        var library = Directory.CreateDirectory(Path.Combine(_outside, "library")).FullName;
        var linked = Path.Combine(_scratch, "linked");
        MakeJunction(linked, library);

        Assert.NotNull(Refusal(linked));
        Assert.NotNull(Refusal(Directory.CreateDirectory(Path.Combine(linked, "below")).FullName));
    }

    [Fact]
    public void AJunctionInTempToTheRealSettingsFolderIsRefused()
    {
        var linked = Path.Combine(_scratch, "linked");
        MakeJunction(linked, Path.GetDirectoryName(_realSettings) ?? "");

        Assert.NotNull(Refusal(linked));
    }

    [Fact]
    public void ASettingsFileThatIsTheRealShortcutIsRefused() =>
        Assert.NotNull(TestCopy.For(Path.Combine(_realStartup, StartupShortcut.FileName))
            ?.RefusalGiven(_realSettings, _realStartup, Path.GetTempPath(), FilePlaces.Instance));

    [Fact]
    public void AHeldFolderCantBeRenamedDeletedOrSwappedForAJunction()
    {
        var parent = Directory.CreateDirectory(Path.Combine(_scratch, "parent")).FullName;
        var folder = Directory.CreateDirectory(Path.Combine(parent, "copy")).FullName;

        using (var held = HeldFolder.Open(folder))
        {
            Assert.NotNull(held);
            _ = Assert.ThrowsAny<IOException>(() => Directory.Move(folder, folder + "-moved"));
            _ = Assert.ThrowsAny<IOException>(() => Directory.Move(parent, parent + "-moved"));
            _ = Assert.ThrowsAny<IOException>(() => Directory.Delete(folder));
            Assert.True(held.Is(folder));
            Assert.False(held.Is(parent));
        }

        // Let go: it's an ordinary folder again.
        Directory.Move(folder, folder + "-moved");
    }

    [Fact]
    public void AMissingFolderCantBeHeld()
    {
        using var held = HeldFolder.Open(Path.Combine(_scratch, "missing"));

        Assert.Null(held);
    }

    [Fact]
    public void AStoreWritesOnlyInTheHeldFolder()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_scratch, "copy")).FullName;
        var other = Directory.CreateDirectory(Path.Combine(_scratch, "other")).FullName;
        using var held = HeldFolder.Open(folder) ?? throw new InvalidOperationException("Not held.");

        new SettingsStore(Path.Combine(folder, "settings.json"), held.Is).Save(new AppSettings());
        var elsewhere = new SettingsStore(Path.Combine(other, "settings.json"), held.Is);

        Assert.True(File.Exists(Path.Combine(folder, "settings.json")));
        _ = Assert.Throws<IOException>(() => elsewhere.Save(new AppSettings()));
        Assert.Empty(Directory.GetFiles(other));
    }

    private static void MakeJunction(string at, string target)
    {
        var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (var arg in new[] { "/c", "mklink", "/J", at, target }) start.ArgumentList.Add(arg);
        using var mklink = Process.Start(start) ?? throw new InvalidOperationException("mklink didn't start.");
        mklink.WaitForExit();
        Assert.True(mklink.ExitCode == 0 && Directory.Exists(at), "couldn't make the junction");
    }
}
