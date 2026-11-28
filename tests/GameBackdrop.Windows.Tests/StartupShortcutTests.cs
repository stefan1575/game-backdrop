using System.Diagnostics;

namespace GameBackdrop.Windows.Tests;

/// <summary>The Startup shortcut as a real <c>.lnk</c>, in a temp folder standing in for the Startup folder.</summary>
public sealed class StartupShortcutTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "GameBackdropTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void Create_writes_a_shortcut_that_starts_the_app_with_its_arguments()
    {
        var shortcut = new StartupShortcut(_folder, @"C:\Tools\GameBackdrop.exe", "--settings \"D:\\My Settings\\s.json\"");

        shortcut.Create();

        Assert.True(shortcut.Exists);
        Assert.Equal(["Game Backdrop.lnk"], Directory.GetFiles(_folder).Select(Path.GetFileName));
        var target = shortcut.Read()!;
        Assert.Equal(@"C:\Tools\GameBackdrop.exe", target.ExePath);
        Assert.Equal("--settings \"D:\\My Settings\\s.json\"", target.Arguments);
    }

    [Fact]
    public void Create_replaces_a_shortcut_to_an_exe_that_moved()
    {
        new StartupShortcut(_folder, @"C:\Old\GameBackdrop.exe", "").Create();

        var moved = new StartupShortcut(_folder, @"C:\New\GameBackdrop.exe", "");
        moved.Create();

        Assert.Equal(@"C:\New\GameBackdrop.exe", moved.Read()!.ExePath);
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Fact]
    public void Remove_deletes_the_shortcut_and_is_harmless_when_it_is_gone()
    {
        var shortcut = new StartupShortcut(_folder, @"C:\Tools\GameBackdrop.exe", "");
        shortcut.Create();

        shortcut.Remove();
        shortcut.Remove();

        Assert.False(shortcut.Exists);
        Assert.Null(shortcut.Read());
    }

    [Fact]
    public void ATestCopysShortcutRefusesAStartupFolderThatIsAJunctionToTheRealOne()
    {
        var real = Directory.CreateDirectory(Path.Combine(_folder, "real Startup")).FullName;
        var realShortcut = new StartupShortcut(real, @"C:\Real\GameBackdrop.exe", "");
        realShortcut.Create();
        var testFolder = Directory.CreateDirectory(Path.Combine(_folder, "test copy")).FullName;
        var linked = Path.Combine(testFolder, "Startup");
        MakeJunction(linked, real);

        var test = new StartupShortcut(linked, @"C:\Scratch\GameBackdrop.exe", "--settings x", notTheRealOne: real);

        _ = Assert.Throws<IOException>(test.Create);
        _ = Assert.Throws<IOException>(test.Remove);
        Assert.Equal(@"C:\Real\GameBackdrop.exe", realShortcut.Read()?.ExePath);
    }

    [Fact]
    public void ATestCopysShortcutRefusesAnyLinkedStartupFolder()
    {
        var elsewhere = Directory.CreateDirectory(Path.Combine(_folder, "elsewhere")).FullName;
        var linked = Path.Combine(Directory.CreateDirectory(Path.Combine(_folder, "test copy")).FullName, "Startup");
        MakeJunction(linked, elsewhere);

        var test = new StartupShortcut(linked, @"C:\Scratch\GameBackdrop.exe", "", notTheRealOne: Path.Combine(_folder, "real Startup"));

        _ = Assert.Throws<IOException>(test.Create);
        Assert.Empty(Directory.GetFiles(elsewhere));
    }

    [Fact]
    public void ATestCopysOwnStartupFolderWorksAsBefore()
    {
        var real = Directory.CreateDirectory(Path.Combine(_folder, "real Startup")).FullName;
        var test = new StartupShortcut(Path.Combine(_folder, "test copy", "Startup"), @"C:\Scratch\GameBackdrop.exe", "", notTheRealOne: real);

        test.Create();
        Assert.True(test.Exists);
        test.Remove();

        Assert.False(test.Exists);
        Assert.Empty(Directory.GetFiles(real));
    }

    [Fact]
    public void FileIdentityKnowsAFolderReachedThroughAJunction()
    {
        var real = Directory.CreateDirectory(Path.Combine(_folder, "real")).FullName;
        var other = Directory.CreateDirectory(Path.Combine(_folder, "other")).FullName;
        var linked = Path.Combine(_folder, "linked");
        MakeJunction(linked, real);

        Assert.True(FileIdentity.Same(linked, real));
        Assert.True(FileIdentity.Same(real.ToUpperInvariant(), real + @"\"));
        Assert.False(FileIdentity.Same(other, real));
        Assert.False(FileIdentity.Same(Path.Combine(_folder, "missing"), Path.Combine(_folder, "missing")));
    }

    private static void MakeJunction(string at, string target)
    {
        // A junction needs no privilege, unlike a symbolic link, and .NET makes only symbolic links.
        var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (var arg in new[] { "/c", "mklink", "/J", at, target }) start.ArgumentList.Add(arg);
        using var mklink = Process.Start(start) ?? throw new InvalidOperationException("mklink didn't start.");
        mklink.WaitForExit();
        Assert.True(mklink.ExitCode == 0 && Directory.Exists(at), "couldn't make the junction");
    }
}
