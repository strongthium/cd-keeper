using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Strongthium.CdKeeper.Files;

/// <summary>Removing files: to Windows' Recycle Bin, where they can be put back from, or for good. Windows deletes for good
/// without a word where a drive's Recycle Bin is switched off, so that's found out first.</summary>
public static partial class RecycleBin
{
    private const string Explorer = @"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket", Policies = @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer";
    private const uint Delete = 3;
    private const ushort Silent = 0x0004, NoConfirmation = 0x0010, AllowUndo = 0x0040, NoErrorBox = 0x0400, WarnWhenGoneForGood = 0x4000;

    /// <summary>Whether files deleted would go to the Recycle Bin: their drive is one of this PC's own, its Recycle Bin is
    /// switched on, and they fit in it. False when that can't be told.</summary>
    public static bool Takes(IReadOnlyList<string> files)
    {
        try
        {
            if (Switched(Policies, "NoRecycleFiles")) return false;
            foreach (var drive in files.Select(Path.GetFullPath).GroupBy(DriveOf, StringComparer.OrdinalIgnoreCase))
            {
                if (drive.Key is not { } root || new DriveInfo(root).DriveType != DriveType.Fixed || VolumeOf(root) is not { } volume) return false;
                using var set = Registry.CurrentUser.OpenSubKey($@"{Explorer}\Volume\{volume}");
                // A drive nobody has set anything for has Windows' usual one, on.
                if (set?.GetValue("NukeOnDelete") is int and not 0) return false;
                var size = drive.Where(File.Exists).Sum(f => new FileInfo(f).Length);
                if (set?.GetValue("MaxCapacity") is int most && size > most * 1024L * 1024) return false;
            }
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        {
            return false;
        }
    }

    /// <summary>Moves files to the Recycle Bin, all as one, so they're put back as one. An <see cref="IOException"/> when it
    /// wouldn't take them, or Windows can't move them.</summary>
    public static void Send(IReadOnlyList<string> files, nint window = 0)
    {
        if (!Takes(files)) throw new IOException("This drive's Recycle Bin is switched off, or hasn't the room for them.");
        // Each path ends with a null, and the list with another.
        var list = Marshal.StringToHGlobalUni(string.Join('\0', files.Select(Path.GetFullPath)) + "\0\0");
        try
        {
            var operation = new Operation { Window = window, What = Delete, From = list, Flags = Silent | NoConfirmation | AllowUndo | NoErrorBox | WarnWhenGoneForGood };
            var result = SHFileOperation(ref operation);
            if (result != 0) throw new IOException($"Windows couldn't move the files to the Recycle Bin (error {result}): one may be in use, or its path too long.");
            if (operation.Aborted != 0) throw new IOException("The files weren't all moved to the Recycle Bin.");
        }
        finally
        {
            Marshal.FreeHGlobal(list);
        }
    }

    /// <summary>Deletes files for good: all of them, or none when one of them is in use (an <see cref="IOException"/>).</summary>
    public static void DeleteForGood(IReadOnlyList<string> files)
    {
        foreach (var file in files)
            using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        foreach (var file in files) File.Delete(file);
    }

    private static bool Switched(string key, string name)
    {
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var set = hive.OpenSubKey(key);
            if (set?.GetValue(name) is int and not 0) return true;
        }
        return false;
    }

    /// <summary>The drive a file is on, or the folder another drive is mounted at.</summary>
    private static string? DriveOf(string path)
    {
        var root = new char[path.Length + 2];
        return GetVolumePathName(path, root, root.Length) ? Text(root) : null;
    }

    /// <summary>A drive's own ID, "{…}", as Explorer keeps its settings under.</summary>
    private static string? VolumeOf(string root)
    {
        var name = new char[64];
        if (!GetVolumeNameForVolumeMountPoint(root, name, name.Length)) return null;
        var text = Text(name);
        var (open, close) = (text.IndexOf('{'), text.IndexOf('}'));
        return open >= 0 && close > open ? text[open..(close + 1)] : null;
    }

    private static string Text(char[] buffer) => new string(buffer).Split('\0')[0];

    /// <summary>SHFILEOPSTRUCTW, as x64 Windows lays it out.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Operation
    {
        public nint Window;
        public uint What;
        public nint From;
        public nint To;
        public ushort Flags;
        public int Aborted;
        public nint NameMappings;
        public nint ProgressTitle;
    }

    [LibraryImport("shell32.dll", EntryPoint = "SHFileOperationW")]
    private static partial int SHFileOperation(ref Operation operation);

    [LibraryImport("kernel32.dll", EntryPoint = "GetVolumePathNameW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetVolumePathName(string path, [Out] char[] root, int length);

    [LibraryImport("kernel32.dll", EntryPoint = "GetVolumeNameForVolumeMountPointW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetVolumeNameForVolumeMountPoint(string root, [Out] char[] name, int length);
}
