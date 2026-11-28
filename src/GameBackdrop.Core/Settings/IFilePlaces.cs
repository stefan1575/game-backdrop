namespace GameBackdrop.Core.Settings;

/// <summary>Where paths lead on disk: the Win32 side answers, through links, junctions, short names and hard links.</summary>
public interface IFilePlaces
{
    /// <summary>Whether both paths exist and lead to the same file or folder.</summary>
    bool Same(string first, string second);

    /// <summary>Whether the file or folder at <paramref name="path"/> is itself a link or junction (a reparse point); false if it isn't there.</summary>
    bool IsLink(string path);
}
