using System.Text.Json;

namespace GameBackdrop.Core.Settings;

public enum SettingsLoadStatus
{
    Loaded,
    /// <summary>No settings file yet: start empty.</summary>
    Missing,
    /// <summary>The file couldn't be read as settings: start empty, and leave the file alone until the next save.</summary>
    Corrupt,
}

public sealed record SettingsLoadResult(AppSettings Settings, SettingsLoadStatus Status, string? Error = null);

/// <summary>Reads and atomically writes the settings JSON file.</summary>
/// <param name="mayWriteIn">
/// A test copy's: whether a folder is still the one it was let write in, asked just before every
/// write (the settings file, its temp file, a corrupt file's copy). A folder it says no to gets an
/// <see cref="IOException"/> and nothing written, so a folder swapped for a link to real data
/// after launch is never written through.
/// </param>
public sealed class SettingsStore(string filePath, Func<string, bool>? mayWriteIn = null)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    public string FilePath { get; } = filePath;

    /// <summary><c>%APPDATA%\GameBackdrop\settings.json</c>.</summary>
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GameBackdrop", "settings.json");

    public SettingsLoadResult Load()
    {
        string json;
        try
        {
            json = File.ReadAllText(FilePath);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return new(new AppSettings(), SettingsLoadStatus.Missing);
        }

        try
        {
            var settings = JsonSerializer.Deserialize<AppSettings>(json, Options)
                ?? throw new JsonException("The settings file holds null.");
            settings.Games ??= [];
            if (settings.Games.Any(g => g is null)) throw new JsonException("The game list holds a null entry.");
            // The JSON reader can leave a non-nullable string null; a game is matched by its path, so it must have one.
            if (settings.Games.Any(g => string.IsNullOrWhiteSpace(g.ExePath)))
                throw new JsonException("A game on the list has no exePath.");
            return new(settings, SettingsLoadStatus.Loaded);
        }
        catch (JsonException e)
        {
            return new(new AppSettings(), SettingsLoadStatus.Corrupt, e.Message);
        }
    }

    /// <summary>Write the settings to a temp file beside the real one, then swap it in.</summary>
    public void Save(AppSettings settings)
    {
        var folder = Folder;
        Directory.CreateDirectory(folder);
        var temp = Path.Combine(folder, $".{Path.GetFileName(FilePath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            RefuseUnlessMayWrite(folder);
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, Options));
            RefuseUnlessMayWrite(folder);
            File.Move(temp, FilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    /// <summary>
    /// Copy the settings file, unreadable as settings, to <c>&lt;name&gt;.corrupt-&lt;time&gt;.json</c>
    /// beside it, so a save over it doesn't lose it. Nothing to do once it's gone.
    /// </summary>
    public void KeepCorruptCopy()
    {
        var folder = Folder;
        var copy = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(FilePath)}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        if (!File.Exists(FilePath)) return;
        RefuseUnlessMayWrite(folder);
        File.Copy(FilePath, copy, overwrite: false);
    }

    private string Folder => Path.GetDirectoryName(Path.GetFullPath(FilePath)) ?? throw new IOException($"The settings file has no folder: {FilePath}");

    private void RefuseUnlessMayWrite(string folder)
    {
        if (mayWriteIn is not null && !mayWriteIn(folder))
            throw new IOException($"{folder} isn't the folder this test copy was started in (it was moved, or now leads somewhere else), so nothing was written.");
    }
}
