using GameBackdrop.Core.Settings;

namespace GameBackdrop.Core.Tests;

public sealed class GameListModelTests : IDisposable
{
    private const string Dota = @"C:\Games\dota 2 beta\game\bin\win64\dota2.exe";
    private const string Novel = @"D:\VN\Novel\novel.exe";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "GameBackdropTests", Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_folder, "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private GameListModel Open() => GameListModel.Load(new SettingsStore(FilePath));

    /// <summary>The list as the settings file holds it now, read by a fresh store.</summary>
    private List<GameEntry> Saved() => new SettingsStore(FilePath).Load().Settings.Games;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AListChangeKeepsTheStartAtLogonChoiceRecordedWhileTheListWasOpen(bool recorded)
    {
        var model = Open();
        var store = new SettingsStore(FilePath);
        var settings = store.Load().Settings;
        settings.StartAtLogon = recorded;
        store.Save(settings);

        model.Add(Dota, "Dota 2");

        Assert.Equal(recorded, new SettingsStore(FilePath).Load().Settings.StartAtLogon);
    }

    [Fact]
    public void AnAddedGameIsSavedAtOnceSwitchedOnWithTheMouseKeptInside()
    {
        var model = Open();

        Assert.Equal(AddResult.Added, model.Add(Dota, "Dota 2"));

        var saved = Assert.Single(Saved());
        Assert.Equal(Dota, saved.ExePath);
        Assert.Equal("Dota 2", saved.DisplayName);
        Assert.True(saved.Enabled);
        Assert.True(saved.KeepMouseInside);
        Assert.Equal(Dota, Assert.Single(model.Games).ExePath);
    }

    [Theory]
    [InlineData(Dota)]
    [InlineData(@"c:\games\DOTA 2 BETA\game\bin\win64\Dota2.EXE")]
    [InlineData("C:/Games/dota 2 beta/game/bin/win64/dota2.exe")]
    public void AddingAGameWhoseExeIsAlreadyListedIsRefusedAndChangesNothing(string samePath)
    {
        var model = Open();
        model.Add(Dota, "Dota 2");
        var before = File.ReadAllText(FilePath);

        Assert.Equal(AddResult.AlreadyListed, model.Add(samePath, "Again"));

        Assert.Equal("Dota 2", Assert.Single(model.Games).DisplayName);
        Assert.Equal(before, File.ReadAllText(FilePath));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("dota2.exe")]
    [InlineData(@"games\dota2.exe")]
    public void AGameWithoutAFullExePathIsRefused(string path)
    {
        var model = Open();

        Assert.Equal(AddResult.NotAFullPath, model.Add(path, null));

        Assert.Empty(model.Games);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void AChangeToTheListKeepsTheHotkeyAsWritten()
    {
        new SettingsStore(FilePath).Save(new AppSettings { Hotkey = "ctrl+shift+F9" });
        var model = Open();

        model.Add(Dota, "Dota 2");

        Assert.Equal("ctrl+shift+F9", model.Hotkey);
        Assert.Equal("ctrl+shift+F9", new SettingsStore(FilePath).Load().Settings.Hotkey);
    }

    [Fact]
    public void ARenamedGameIsSavedUnderItsNewName()
    {
        var model = Open();
        model.Add(Dota, "dota2");

        Assert.True(model.Rename(Dota.ToUpperInvariant(), "  Dota 2  "));

        Assert.Equal("Dota 2", Assert.Single(Saved()).DisplayName);
        Assert.Equal("Dota 2", Assert.Single(model.Games).Name);
    }

    [Fact]
    public void AGameRenamedToNothingGoesBackToItsExeName()
    {
        var model = Open();
        model.Add(Dota, "Dota 2");

        model.Rename(Dota, " ");

        Assert.Null(Assert.Single(Saved()).DisplayName);
        Assert.Equal("dota2", Assert.Single(model.Games).Name);
    }

    [Fact]
    public void AGameSwitchedOffAndOnAgainIsSavedEachTime()
    {
        var model = Open();
        model.Add(Dota, "Dota 2");

        Assert.True(model.SetEnabled(Dota, false));
        Assert.False(Assert.Single(Saved()).Enabled);
        Assert.False(Assert.Single(model.Games).Enabled);

        model.SetEnabled(Dota, true);
        Assert.True(Assert.Single(Saved()).Enabled);
    }

    [Fact]
    public void KeepMouseInsideSwitchedOffIsSaved()
    {
        var model = Open();
        model.Add(Dota, "Dota 2");

        Assert.True(model.SetKeepMouseInside(Dota, false));

        Assert.False(Assert.Single(Saved()).KeepMouseInside);
        Assert.True(Assert.Single(Saved()).Enabled);
    }

    [Fact]
    public void ARemovedGameIsGoneFromTheFileAndTheOthersStay()
    {
        var model = Open();
        model.Add(Dota, "Dota 2");
        model.Add(Novel, "Novel");

        Assert.True(model.Remove(Dota));

        Assert.Equal(Novel, Assert.Single(Saved()).ExePath);
        Assert.Equal(Novel, Assert.Single(model.Games).ExePath);
    }

    [Fact]
    public void AChangeToAGameNotOnTheListIsRefused()
    {
        var model = Open();
        model.Add(Dota, "Dota 2");

        Assert.False(model.Rename(Novel, "Novel"));
        Assert.False(model.SetEnabled(Novel, false));
        Assert.False(model.SetKeepMouseInside(Novel, false));
        Assert.False(model.Remove(Novel));

        Assert.Equal(Dota, Assert.Single(Saved()).ExePath);
    }

    [Fact]
    public void TheListReloadsAsItWasSavedWithTheGamesInOrder()
    {
        var model = Open();
        model.Add(Dota, "Dota 2");
        model.Add(Novel, null);
        model.SetEnabled(Novel, false);

        var reloaded = Open();

        Assert.Equal([("Dota 2", true), ("novel", false)], reloaded.Games.Select(g => (g.Name, g.Enabled)));
    }

    [Fact]
    public void AChangeThatCannotBeSavedThrowsAndLeavesTheListAsItWas()
    {
        var model = Open();
        model.Add(Dota, "Dota 2");
        using (File.Open(FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Throws<SettingsSaveException>(() => model.SetEnabled(Dota, false));
            Assert.Throws<SettingsSaveException>(() => model.Add(Novel, "Novel"));
        }

        Assert.True(Assert.Single(model.Games).Enabled);
        Assert.True(Assert.Single(Saved()).Enabled);
        Assert.Empty(Directory.GetFiles(_folder, "*.tmp"));
    }

    /// <summary>A file written by hand with the same exe twice (other case, forward slashes), both on.</summary>
    private void WriteDuplicateEntries()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(FilePath, """
            { "games": [
              { "exePath": "C:\\Games\\x.exe", "displayName": "X" },
              { "exePath": "c:/games/X.exe", "displayName": "X again" }
            ] }
            """);
    }

    [Fact]
    public void AGameListedTwiceByHandIsSwitchedOffByOneChange()
    {
        WriteDuplicateEntries();
        var model = Open();

        model.SetEnabled(@"C:\Games\x.exe", false);

        Assert.Equal(2, Saved().Count);
        Assert.All(Saved(), g => Assert.False(g.Enabled));
        Assert.Null(model.ToGameList().FindEnabled(@"C:\Games\x.exe"));
    }

    [Fact]
    public void AGameListedTwiceByHandIsRenamedAndRemovedByOneChange()
    {
        WriteDuplicateEntries();
        var model = Open();

        model.Rename(@"C:\Games\x.exe", "Same game");
        Assert.All(Saved(), g => Assert.Equal("Same game", g.DisplayName));

        model.Remove("c:/games/X.exe");
        Assert.Empty(Saved());
        Assert.Empty(model.Games);
    }

    [Fact]
    public void AChangeLeavesTheEntriesReadBeforeItAsTheyWere()
    {
        var model = Open();
        model.Add(Dota, "Dota 2");
        var before = model.Games[0];

        model.SetEnabled(Dota, false);
        model.Rename(Dota, "Renamed");

        Assert.True(before.Enabled);
        Assert.Equal("Dota 2", before.DisplayName);
    }

    [Fact]
    public void EachSavedChangeIsAnnouncedOnceAndARefusedOneIsNot()
    {
        var model = Open();
        var announced = 0;
        model.Changed += () => announced++;

        model.Add(Dota, "Dota 2");
        model.Add(Dota, "Again");
        model.Rename(Dota, "Dota");
        model.Remove(Novel);

        Assert.Equal(2, announced);
    }

    [Fact]
    public void ACorruptFileIsCopiedAsideBeforeTheFirstChangeOverwritesIt()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(FilePath, "{ not json");
        var model = Open();
        Assert.Equal(SettingsLoadStatus.Corrupt, model.LoadStatus);
        Assert.Equal("{ not json", File.ReadAllText(FilePath));

        model.Add(Dota, "Dota 2");
        model.Add(Novel, "Novel");

        var copy = Assert.Single(Directory.GetFiles(_folder, "settings.corrupt-*.json"));
        Assert.Equal("{ not json", File.ReadAllText(copy));
        Assert.Equal(2, Saved().Count);
    }
}
