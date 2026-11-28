using Microsoft.Win32.SafeHandles;

namespace GameBackdrop.Windows;

/// <summary>
/// A folder kept open for as long as this lives, sharing read and write but not delete: while it
/// is held, Windows refuses to rename, delete or replace it (with a link to somewhere else, say),
/// or any folder above it, so its path keeps leading to it. A test copy holds its settings folder.
/// </summary>
public sealed class HeldFolder : IDisposable
{
    private readonly SafeFileHandle _handle;
    private readonly (uint Volume, ulong Index) _identity;

    private HeldFolder(SafeFileHandle handle, (uint Volume, ulong Index) identity)
    {
        _handle = handle;
        _identity = identity;
    }

    /// <summary>Hold <paramref name="folder"/>, or null if it isn't an existing folder or can't be held.</summary>
    public static HeldFolder? Open(string folder)
    {
        if (!Directory.Exists(folder)) return null;
        var handle = FileIdentity.OpenUndeletable(folder);
        if (handle.IsInvalid || FileIdentity.Of(handle) is not { } identity)
        {
            handle.Dispose();
            return null;
        }
        return new(handle, identity);
    }

    /// <summary>Whether <paramref name="path"/> leads to the held folder.</summary>
    public bool Is(string path) => FileIdentity.Of(path) == _identity;

    public void Dispose() => _handle.Dispose();
}
