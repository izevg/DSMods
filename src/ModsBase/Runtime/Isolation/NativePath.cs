using System;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace DojinshiShop.ModsBase.Runtime.Isolation;

internal static class NativePath
{
    private const uint FileShareAll = 0x00000001u | 0x00000002u | 0x00000004u;
    private const uint OpenExisting = 3u;
    internal const uint FileFlagBackupSemantics = 0x02000000u;
    private const uint VolumeNameDos = 0x0u;

    internal static string ResolveCanonicalDirectory(string path)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return ResolvePosixPath(path);
        }

        using SafeFileHandle handle = OpenWindowsHandle(path, FileFlagBackupSemantics);
        return handle.IsInvalid ? string.Empty : GetWindowsFinalPath(handle);
    }

    internal static SafeFileHandle OpenWindowsHandle(string path, uint flags) =>
        NativeMethods.CreateFileW(
            path,
            0u,
            FileShareAll,
            IntPtr.Zero,
            OpenExisting,
            flags,
            IntPtr.Zero
        );

    internal static string GetWindowsFinalPath(SafeFileHandle handle)
    {
        char[] buffer = new char[512];
        uint len = NativeMethods.GetFinalPathNameByHandleW(
            handle,
            buffer,
            (uint)buffer.Length,
            VolumeNameDos
        );
        if (len == 0)
        {
            return string.Empty;
        }

        if (len >= buffer.Length)
        {
            buffer = new char[len + 1];
            len = NativeMethods.GetFinalPathNameByHandleW(
                handle,
                buffer,
                (uint)buffer.Length,
                VolumeNameDos
            );
            if (len == 0 || len >= buffer.Length)
            {
                return string.Empty;
            }
        }

        string raw = new(buffer, 0, (int)len);
        if (raw.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            return @"\\" + raw.Substring(8);
        }

        return raw.StartsWith(@"\\?\", StringComparison.Ordinal) ? raw.Substring(4) : raw;
    }

    internal static string ResolvePosixPath(string path)
    {
        IntPtr resolvedPtr = NativeMethods.Realpath(path, IntPtr.Zero);
        if (resolvedPtr == IntPtr.Zero)
        {
            return string.Empty;
        }

        try
        {
            return ReadNullTerminatedUtf8(resolvedPtr);
        }
        finally
        {
            NativeMethods.Free(resolvedPtr);
        }
    }

    internal static string ReadNullTerminatedUtf8(IntPtr ptr)
    {
        int length = 0;
        while (Marshal.ReadByte(ptr, length) != 0)
        {
            length++;
        }

        if (length == 0)
        {
            return string.Empty;
        }

        byte[] bytes = new byte[length];
        Marshal.Copy(ptr, bytes, 0, length);
        return Encoding.UTF8.GetString(bytes);
    }

    private static class NativeMethods
    {
        [DllImport(
            "kernel32.dll",
            CharSet = CharSet.Unicode,
            SetLastError = true,
            ExactSpelling = true
        )]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern SafeFileHandle CreateFileW(
            string lpFileName,
            uint dwDesiredAccess,
            uint dwShareMode,
            IntPtr lpSecurityAttributes,
            uint dwCreationDisposition,
            uint dwFlagsAndAttributes,
            IntPtr hTemplateFile
        );

        [DllImport(
            "kernel32.dll",
            CharSet = CharSet.Unicode,
            SetLastError = true,
            ExactSpelling = true
        )]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint GetFinalPathNameByHandleW(
            SafeFileHandle hFile,
            [Out] char[] lpszFilePath,
            uint cchFilePath,
            uint dwFlags
        );

        [DllImport(
            "libc",
            EntryPoint = "realpath",
            CharSet = CharSet.Ansi,
            SetLastError = true,
            ExactSpelling = true,
            BestFitMapping = false,
            ThrowOnUnmappableChar = true
        )]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern IntPtr Realpath(string path, IntPtr resolvedPath);

        [DllImport("libc", EntryPoint = "free", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern void Free(IntPtr ptr);
    }
}
