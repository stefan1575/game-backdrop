using GameBackdrop.Core.Settings;

namespace GameBackdrop.Windows;

/// <summary>Where paths lead, by <see cref="FileIdentity"/>; a link is a reparse point.</summary>
public sealed class FilePlaces : IFilePlaces
{
    public static FilePlaces Instance { get; } = new();

    public bool Same(string first, string second) => FileIdentity.Same(first, second);

    public bool IsLink(string path)
    {
        try
        {
            return File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
    }
}
