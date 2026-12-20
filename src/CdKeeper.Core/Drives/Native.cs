using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Strongthium.CdKeeper.Drives;

/// <summary>The Windows calls a CD drive is reached through: opening it, and the device I/O controls for its identity,
/// its adapter's limits, ejecting, and SCSI commands passed straight to it.</summary>
internal static partial class Native
{
    public const uint GenericRead = 0x80000000, GenericWrite = 0x40000000;
    public const uint ShareRead = 1, ShareWrite = 2;
    public const uint OpenExisting = 3;

    public const uint IoctlStorageQueryProperty = 0x002D1400;
    public const uint IoctlScsiPassThroughDirect = 0x0004D014;
    public const uint IoctlStorageEjectMedia = 0x002D4808;
    public const uint IoctlStorageLoadMedia = 0x002D480C;
    public const uint IoctlStorageMediaRemoval = 0x002D4804;
    public const uint IoctlStorageCheckVerify2 = 0x002D0800;

    public const int StorageDeviceProperty = 0, StorageAdapterProperty = 1;

    public const byte ScsiIoctlDataIn = 1, ScsiIoctlDataUnspecified = 2;

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint creation, uint flags, nint template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static unsafe partial bool DeviceIoControl(SafeFileHandle device, uint code, void* input, int inputLength, void* output, int outputLength, out int returned, nint overlapped);

    /// <summary>SCSI_PASS_THROUGH_DIRECT, as x64 Windows lays it out (56 bytes), with room for the sense data after it.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct PassThrough
    {
        public ushort Length;
        public byte ScsiStatus;
        public byte PathId;
        public byte TargetId;
        public byte Lun;
        public byte CdbLength;
        public byte SenseInfoLength;
        public byte DataIn;
        public uint DataTransferLength;
        public uint TimeOutValue;
        public void* DataBuffer;
        public uint SenseInfoOffset;
        public fixed byte Cdb[16];
    }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct PassThroughWithSense
    {
        public PassThrough Command;
        public fixed byte Sense[32];
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PropertyQuery
    {
        public int PropertyId;
        public int QueryType;
        public int Additional;
    }
}

/// <summary>Keeps Windows from asking the person to insert a disc, or to retry, when the program looks at an empty drive.</summary>
public static partial class DriveErrors
{
    private const uint FailCriticalErrors = 0x0001, NoOpenFileErrorBox = 0x8000;

    public static void Quiet() => SetErrorMode(FailCriticalErrors | NoOpenFileErrorBox);

    [LibraryImport("kernel32.dll")]
    private static partial uint SetErrorMode(uint mode);
}
