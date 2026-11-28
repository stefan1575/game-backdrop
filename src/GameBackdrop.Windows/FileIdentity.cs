using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace GameBackdrop.Windows;

/// <summary>
/// The file or folder a path leads to, named by its volume and file index: two paths are the same
/// place however they get there (a junction, a symbolic link, a short 8.3 name, a hard link, other
/// case or slashes). Opening asks for no access at all, only the handle's identity.
/// </summary>
public static class FileIdentity
{
    private const uint OpenExisting = 3;
    private const uint FileShareAll = 0x1 | 0x2 | 0x4;
    // Lets a folder be opened; links and junctions are followed to what they lead to.
    private const uint FileFlagBackupSemantics = 0x02000000;

    /// <summary>Whether both paths exist and lead to the same file or folder.</summary>
    public static bool Same(string first, string second) =>
        Of(first) is { } a && Of(second) is { } b && a == b;

    /// <summary>The volume and file index <paramref name="path"/> leads to, or null if it isn't there.</summary>
    public static (uint Volume, ulong Index)? Of(string path)
    {
        using var handle = CreateFile(path, 0, FileShareAll, 0, OpenExisting, FileFlagBackupSemantics, 0);
        if (handle.IsInvalid || !GetFileInformationByHandle(handle, out var info)) return null;
        return (info.VolumeSerialNumber, ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public uint CreationTimeLow, CreationTimeHigh;
        public uint LastAccessTimeLow, LastAccessTimeHigh;
        public uint LastWriteTimeLow, LastWriteTimeHigh;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh, FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh, FileIndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateFileW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode, nint lpSecurityAttributes,
        uint dwCreationDisposition, uint dwFlagsAndAttributes, nint hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle hFile, out ByHandleFileInformation lpFileInformation);
}
