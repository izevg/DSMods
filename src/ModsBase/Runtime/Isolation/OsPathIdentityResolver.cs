using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Isolation;
using Microsoft.Win32.SafeHandles;
using static DojinshiShop.ModsBase.Runtime.Isolation.NativePath;

namespace DojinshiShop.ModsBase.Runtime.Isolation;

internal sealed class OsPathIdentityResolver : IPathIdentityResolver
{
    private const uint FileAttributeDirectory = 0x00000010u;
    private const uint FileAttributeReparsePoint = 0x00000400u;
    private const uint InvalidFileAttributes = 0xFFFFFFFFu;

    private const int WinErrorFileNotFound = 2;
    private const int WinErrorPathNotFound = 3;

    private const int AtFdcwd = -100;
    private const int AtSymlinkNofollow = 0x100;
    private const uint StatxType = 0x00000001u;
    private const uint StatxNlink = 0x00000004u;
    private const uint StatxIno = 0x00000100u;
    private const ushort PosixFileTypeMask = 0xF000;
    private const ushort PosixDirType = 0x4000;
    private const ushort PosixRegularFileType = 0x8000;
    private const ushort PosixSymlinkType = 0xA000;
    private const int StatxBufferSize = 256;
    private const int PosixEnoent = 2;
    private const int PosixEnotdir = 20;

    internal static OsPathIdentityResolver Instance { get; } = new();

    private static readonly WineGetUnixFileNameDelegate? WineGetUnixFileName =
        ResolveWineUnixConverter();

    private OsPathIdentityResolver() { }

    public PathProbeKind ProbePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return PathProbeKind.Indeterminate;
        }

        return RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? ProbeWindowsPath(path)
            : ProbePosixPath(path);
    }

    public LinkProbeKind ProbeLink(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return LinkProbeKind.Indeterminate;
        }

        return RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? ProbeWindowsLink(path)
            : ProbePosixLink(path);
    }

    public bool TryResolveIdentity(string path, out PathIdentity identity)
    {
        identity = default;
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        return RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? TryResolveWindowsIdentity(path, directory: true, out identity)
            : TryResolvePosixIdentity(path, PosixDirType, out identity);
    }

    internal static bool TryResolveFileIdentity(string path, out PathIdentity identity) =>
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? TryResolveWindowsIdentity(path, directory: false, out identity)
            : TryResolvePosixIdentity(path, PosixRegularFileType, out identity);

    public DisposableDirectoryState InspectDisposableDirectory(string path, string markerFileName)
    {
        PathProbeKind dirProbe = ProbePath(path);
        if (dirProbe == PathProbeKind.NotFound)
        {
            return DisposableDirectoryState.NotFound;
        }

        if (dirProbe != PathProbeKind.Directory || ProbeLink(path) != LinkProbeKind.NotLink)
        {
            return DisposableDirectoryState.NotFresh;
        }

        try
        {
            int count = 0;
            bool hasValidMarker = false;
            foreach (string entry in Directory.EnumerateFileSystemEntries(path))
            {
                count++;
                if (count > 1)
                {
                    return DisposableDirectoryState.NotFresh;
                }

                string name = Path.GetFileName(entry);
                if (
                    string.Equals(name, markerFileName, StringComparison.Ordinal)
                    && IsLocalRegularMarker(path, entry, markerFileName)
                )
                {
                    hasValidMarker = true;
                }
            }

            return count == 1 && hasValidMarker
                ? DisposableDirectoryState.FreshDisposable
                : DisposableDirectoryState.NotFresh;
        }
        catch (IOException)
        {
            return DisposableDirectoryState.NotFresh;
        }
        catch (UnauthorizedAccessException)
        {
            return DisposableDirectoryState.NotFresh;
        }
    }

    public IReadOnlyList<string> GetAllowedTempRoots()
    {
        var roots = new List<string>(2);
        string systemTemp = Path.GetTempPath();
        if (
            !string.IsNullOrWhiteSpace(systemTemp)
            && ProbePath(systemTemp) == PathProbeKind.Directory
        )
        {
            roots.Add(systemTemp);
        }

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            const string protonTmp = @"Z:\tmp";
            if (ProbePath(protonTmp) == PathProbeKind.Directory)
            {
                roots.Add(protonTmp);
            }
        }
        else if (ProbePath("/tmp") == PathProbeKind.Directory)
        {
            bool alreadyListed = false;
            for (int i = 0; i < roots.Count; i++)
            {
                if (string.Equals(roots[i].TrimEnd('/'), "/tmp", StringComparison.Ordinal))
                {
                    alreadyListed = true;
                    break;
                }
            }

            if (!alreadyListed)
            {
                roots.Add("/tmp");
            }
        }

        return roots;
    }

    private static bool IsLocalRegularMarker(
        string directoryPath,
        string markerPath,
        string markerFileName
    ) =>
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? IsWindowsLocalRegularMarker(directoryPath, markerPath, markerFileName)
            : IsPosixRegularMarker(markerPath);

    internal static bool IsLocalSingleLinkFile(string directory, string file) =>
        IsLocalRegularMarker(directory, file, Path.GetFileName(file));

    private static bool IsPosixRegularMarker(string markerPath)
    {
        if (
            !TryPosixStatx(
                markerPath,
                AtSymlinkNofollow,
                StatxType | StatxNlink,
                out StatxInfo info,
                out int _
            )
        )
        {
            return false;
        }

        return (info.Mask & (StatxType | StatxNlink)) == (StatxType | StatxNlink)
            && info.LinkCount == 1
            && (info.Mode & PosixFileTypeMask) == PosixRegularFileType;
    }

    private static bool IsWindowsLocalRegularMarker(
        string directoryPath,
        string markerPath,
        string markerFileName
    )
    {
        uint attrs = NativeMethods.GetFileAttributesW(markerPath);
        if (
            attrs == InvalidFileAttributes
            || (attrs & (FileAttributeDirectory | FileAttributeReparsePoint)) != 0
        )
        {
            return false;
        }

        using SafeFileHandle file = OpenWindowsHandle(markerPath, 0u);
        if (
            file.IsInvalid
            || !NativeMethods.GetFileInformationByHandle(file, out ByHandleFileInformation fileInfo)
            || fileInfo.NumberOfLinks != 1
        )
            return false;

        if (
            !TryResolveWindowsCanonicalPair(
                directoryPath,
                markerPath,
                out string dirCanon,
                out string markerCanon
            )
        )
        {
            return false;
        }

        bool isUnixCanonical = dirCanon.StartsWith('/');
        char sep = isUnixCanonical ? '/' : '\\';
        StringComparison comparison = isUnixCanonical
            ? StringComparison.Ordinal
            : StringComparison.OrdinalIgnoreCase;
        string trimmedDir = dirCanon.TrimEnd('/', '\\');
        return string.Equals(markerCanon, trimmedDir + sep + markerFileName, comparison);
    }

    private static bool TryResolveWindowsCanonicalPair(
        string directoryPath,
        string markerPath,
        out string dirCanon,
        out string markerCanon
    )
    {
        dirCanon = string.Empty;
        markerCanon = string.Empty;

        if (WineGetUnixFileName != null)
        {
            dirCanon = TryGetWineUnixPath(directoryPath);
            markerCanon = TryGetWineUnixPath(markerPath);
            return dirCanon.Length > 0 && markerCanon.Length > 0;
        }

        using SafeFileHandle dirHandle = OpenWindowsHandle(directoryPath, FileFlagBackupSemantics);
        using SafeFileHandle markerHandle = OpenWindowsHandle(markerPath, 0u);
        if (dirHandle.IsInvalid || markerHandle.IsInvalid)
        {
            return false;
        }

        if (
            !NativeMethods.GetFileInformationByHandle(
                markerHandle,
                out ByHandleFileInformation markerInfo
            )
            || (markerInfo.FileAttributes & (FileAttributeDirectory | FileAttributeReparsePoint))
                != 0
        )
        {
            return false;
        }

        dirCanon = GetWindowsFinalPath(dirHandle);
        markerCanon = GetWindowsFinalPath(markerHandle);
        return dirCanon.Length > 0 && markerCanon.Length > 0;
    }

    private static PathProbeKind ProbeWindowsPath(string path)
    {
        uint attrs = NativeMethods.GetFileAttributesW(path);
        if (attrs == InvalidFileAttributes)
        {
            int err = Marshal.GetLastWin32Error();
            return err is WinErrorFileNotFound or WinErrorPathNotFound
                ? PathProbeKind.NotFound
                : PathProbeKind.Indeterminate;
        }

        if ((attrs & FileAttributeReparsePoint) != 0)
        {
            using SafeFileHandle handle = OpenWindowsHandle(path, FileFlagBackupSemantics);
            if (
                handle.IsInvalid
                || !NativeMethods.GetFileInformationByHandle(
                    handle,
                    out ByHandleFileInformation info
                )
            )
            {
                return PathProbeKind.Indeterminate;
            }

            return (info.FileAttributes & FileAttributeDirectory) != 0
                ? PathProbeKind.Directory
                : PathProbeKind.NotDirectory;
        }

        return (attrs & FileAttributeDirectory) != 0
            ? PathProbeKind.Directory
            : PathProbeKind.NotDirectory;
    }

    private static LinkProbeKind ProbeWindowsLink(string path)
    {
        uint attrs = NativeMethods.GetFileAttributesW(path);
        if (attrs == InvalidFileAttributes)
        {
            int err = Marshal.GetLastWin32Error();
            return err is WinErrorFileNotFound or WinErrorPathNotFound
                ? LinkProbeKind.NotFound
                : LinkProbeKind.Indeterminate;
        }

        return (attrs & FileAttributeReparsePoint) != 0
            ? LinkProbeKind.Link
            : LinkProbeKind.NotLink;
    }

    private static bool TryResolveWindowsIdentity(
        string path,
        bool directory,
        out PathIdentity identity
    )
    {
        identity = default;
        using SafeFileHandle handle = OpenWindowsHandle(path, FileFlagBackupSemantics);
        if (handle.IsInvalid)
        {
            return false;
        }

        if (
            !NativeMethods.GetFileInformationByHandle(handle, out ByHandleFileInformation info)
            || ((info.FileAttributes & FileAttributeDirectory) != 0) != directory
            || (info.FileAttributes & FileAttributeReparsePoint) != 0
        )
        {
            return false;
        }

        string canonical = TryGetWineUnixPath(path);
        if (canonical.Length == 0)
        {
            canonical = GetWindowsFinalPath(handle);
        }

        if (canonical.Length == 0)
        {
            return false;
        }

        identity = new PathIdentity(
            info.VolumeSerialNumber,
            info.FileIndexHigh,
            info.FileIndexLow,
            canonical
        );
        return identity.HasFileId;
    }

    private static string TryGetWineUnixPath(string dosPath)
    {
        if (WineGetUnixFileName == null)
        {
            return string.Empty;
        }

        IntPtr ptr = WineGetUnixFileName(dosPath);
        if (ptr == IntPtr.Zero)
        {
            return string.Empty;
        }

        try
        {
            return ReadNullTerminatedUtf8(ptr);
        }
        finally
        {
            _ = NativeMethods.HeapFree(NativeMethods.GetProcessHeap(), 0u, ptr);
        }
    }

    private static WineGetUnixFileNameDelegate? ResolveWineUnixConverter()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return null;
        }

        IntPtr kernel32 = NativeMethods.GetModuleHandleW("kernel32.dll");
        if (kernel32 == IntPtr.Zero)
        {
            return null;
        }

        IntPtr proc = NativeMethods.GetProcAddress(kernel32, "wine_get_unix_file_name");
        return proc != IntPtr.Zero
            ? Marshal.GetDelegateForFunctionPointer<WineGetUnixFileNameDelegate>(proc)
            : null;
    }

    private static PathProbeKind ProbePosixPath(string path)
    {
        if (!TryPosixStatx(path, AtSymlinkNofollow, StatxType, out StatxInfo info, out int err))
        {
            return err switch
            {
                PosixEnoent => PathProbeKind.NotFound,
                PosixEnotdir => PathProbeKind.NotDirectory,
                _ => PathProbeKind.Indeterminate,
            };
        }

        if ((info.Mask & StatxType) == 0)
        {
            return PathProbeKind.Indeterminate;
        }

        ushort fileType = (ushort)(info.Mode & PosixFileTypeMask);
        if (fileType == PosixDirType)
        {
            return PathProbeKind.Directory;
        }

        if (fileType != PosixSymlinkType)
        {
            return PathProbeKind.NotDirectory;
        }

        return ProbePosixFollowedTarget(path);
    }

    private static PathProbeKind ProbePosixFollowedTarget(string path)
    {
        if (!TryPosixStatx(path, 0, StatxType, out StatxInfo info, out int _))
        {
            return PathProbeKind.Indeterminate;
        }

        if ((info.Mask & StatxType) == 0)
        {
            return PathProbeKind.Indeterminate;
        }

        return (info.Mode & PosixFileTypeMask) == PosixDirType
            ? PathProbeKind.Directory
            : PathProbeKind.NotDirectory;
    }

    private static LinkProbeKind ProbePosixLink(string path)
    {
        if (!TryPosixStatx(path, AtSymlinkNofollow, StatxType, out StatxInfo info, out int err))
        {
            return err == PosixEnoent ? LinkProbeKind.NotFound : LinkProbeKind.Indeterminate;
        }

        if ((info.Mask & StatxType) == 0)
        {
            return LinkProbeKind.Indeterminate;
        }

        return (info.Mode & PosixFileTypeMask) == PosixSymlinkType
            ? LinkProbeKind.Link
            : LinkProbeKind.NotLink;
    }

    private static bool TryResolvePosixIdentity(string path, ushort kind, out PathIdentity identity)
    {
        identity = default;
        if (
            !TryPosixStatx(
                path,
                AtSymlinkNofollow,
                StatxType | StatxIno,
                out StatxInfo info,
                out int _
            )
        )
        {
            return false;
        }

        if (
            (info.Mask & (StatxType | StatxIno)) != (StatxType | StatxIno)
            || (info.Mode & PosixFileTypeMask) != kind
        )
        {
            return false;
        }

        string canonical = ResolvePosixPath(path);
        if (canonical.Length == 0)
        {
            return false;
        }

        identity = new PathIdentity(info.DeviceId, 0UL, info.Inode, canonical);
        return identity.HasFileId;
    }

    private static bool TryPosixStatx(
        string path,
        int flags,
        uint mask,
        out StatxInfo info,
        out int errorNumber
    )
    {
        byte[] buf = new byte[StatxBufferSize];
        int rc = NativeMethods.Statx(AtFdcwd, path, flags, mask, buf);
        if (rc != 0)
        {
            info = default;
            errorNumber = Marshal.GetLastWin32Error();
            return false;
        }

        uint returnedMask = BitConverter.ToUInt32(buf, 0x00);
        ushort mode = BitConverter.ToUInt16(buf, 0x1C);
        ulong inode = BitConverter.ToUInt64(buf, 0x20);
        uint devMajor = BitConverter.ToUInt32(buf, 0x88);
        uint devMinor = BitConverter.ToUInt32(buf, 0x8C);
        uint linkCount = BitConverter.ToUInt32(buf, 0x10);
        info = new StatxInfo(
            returnedMask,
            mode,
            ((ulong)devMajor << 32) | devMinor,
            inode,
            linkCount
        );
        errorNumber = 0;
        return true;
    }

    [StructLayout(LayoutKind.Auto)]
    private readonly struct StatxInfo(
        uint mask,
        ushort mode,
        ulong deviceId,
        ulong inode,
        uint linkCount
    )
    {
        internal uint Mask { get; } = mask;

        internal ushort Mode { get; } = mode;

        internal ulong DeviceId { get; } = deviceId;

        internal ulong Inode { get; } = inode;

        internal uint LinkCount { get; } = linkCount;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr WineGetUnixFileNameDelegate(
        [MarshalAs(UnmanagedType.LPWStr)] string dosPath
    );

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint LowDateTime;
        public uint HighDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public FileTime CreationTime;
        public FileTime LastAccessTime;
        public FileTime LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    private static class NativeMethods
    {
        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetFileInformationByHandle(
            SafeFileHandle hFile,
            out ByHandleFileInformation lpFileInformation
        );

        [DllImport(
            "kernel32.dll",
            CharSet = CharSet.Unicode,
            SetLastError = true,
            ExactSpelling = true
        )]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint GetFileAttributesW(string lpFileName);

        [DllImport(
            "kernel32.dll",
            CharSet = CharSet.Unicode,
            SetLastError = true,
            ExactSpelling = true
        )]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern IntPtr GetModuleHandleW(string lpModuleName);

        [DllImport(
            "kernel32.dll",
            CharSet = CharSet.Ansi,
            SetLastError = true,
            ExactSpelling = true,
            BestFitMapping = false,
            ThrowOnUnmappableChar = true
        )]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern IntPtr GetProcAddress(IntPtr hModule, string lpProcName);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern IntPtr GetProcessHeap();

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool HeapFree(IntPtr hHeap, uint dwFlags, IntPtr lpMem);

        [DllImport(
            "libc",
            EntryPoint = "statx",
            CharSet = CharSet.Ansi,
            SetLastError = true,
            ExactSpelling = true,
            BestFitMapping = false,
            ThrowOnUnmappableChar = true
        )]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern int Statx(
            int dirfd,
            string pathname,
            int flags,
            uint mask,
            [Out] byte[] statxbuf
        );
    }
}
