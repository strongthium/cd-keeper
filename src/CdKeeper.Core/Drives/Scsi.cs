using System.Buffers.Binary;
using Microsoft.Win32.SafeHandles;

namespace Strongthium.CdKeeper.Drives;

/// <summary>What a drive said when a command failed: its sense key and the additional sense code and qualifier.</summary>
public readonly record struct Sense(byte Key, byte Code, byte Qualifier)
{
    public bool NoMedium => Key == 2 && Code == 0x3A;
    public bool NotReady => Key == 2;
    public bool MediumError => Key == 3;

    public override string ToString() => (Key, Code) switch
    {
        (2, 0x3A) => "There's no disc in the drive.",
        (2, 0x04) => "The drive is getting ready.",
        (2, _) => "The drive isn't ready.",
        (3, _) => $"The disc couldn't be read there (medium error {Code:X2}/{Qualifier:X2}).",
        (4, _) => $"The drive failed (hardware error {Code:X2}/{Qualifier:X2}).",
        (5, _) => $"The drive doesn't take that command (illegal request {Code:X2}/{Qualifier:X2}).",
        (6, _) => "The disc was changed.",
        _ => $"The drive said {Key:X}/{Code:X2}/{Qualifier:X2}.",
    };
}

/// <summary>A SCSI command a drive didn't carry out.</summary>
public sealed class ScsiException(string message, Sense? sense = null) : IOException(message)
{
    public Sense? Sense { get; } = sense;
}

/// <summary>
/// SCSI (MMC) commands sent straight to a drive through Windows' pass-through: what CD rippers use, since only it reads
/// audio sectors raw, with their C2 error bits, and the disc's CD-Text and codes.
/// </summary>
internal static class Scsi
{
    /// <summary>Sends a command; with <paramref name="buffer"/>, the data comes back in it. The buffer has to be aligned
    /// as the drive's adapter asks (<see cref="AlignedBuffer"/>).</summary>
    public static unsafe void Run(SafeFileHandle drive, ReadOnlySpan<byte> cdb, Span<byte> buffer, int timeoutSeconds = 30)
    {
        if (cdb.Length > 16) throw new ArgumentException("A CDB is at most 16 bytes.", nameof(cdb));
        var command = new Native.PassThroughWithSense();
        command.Command.Length = (ushort)sizeof(Native.PassThrough);
        command.Command.CdbLength = (byte)cdb.Length;
        command.Command.SenseInfoLength = 32;
        command.Command.SenseInfoOffset = (uint)sizeof(Native.PassThrough);
        command.Command.DataIn = buffer.IsEmpty ? Native.ScsiIoctlDataUnspecified : Native.ScsiIoctlDataIn;
        command.Command.DataTransferLength = (uint)buffer.Length;
        command.Command.TimeOutValue = (uint)timeoutSeconds;
        for (var i = 0; i < cdb.Length; i++) command.Command.Cdb[i] = cdb[i];
        fixed (byte* data = buffer)
        {
            command.Command.DataBuffer = data;
            var size = sizeof(Native.PassThroughWithSense);
            if (!Native.DeviceIoControl(drive, Native.IoctlScsiPassThroughDirect, &command, size, &command, size, out _, 0))
                throw new ScsiException($"Windows wouldn't pass the command to the drive (error {System.Runtime.InteropServices.Marshal.GetLastPInvokeError()}).");
        }
        if (command.Command.ScsiStatus != 0)
        {
            var sense = new Sense((byte)(command.Sense[2] & 0x0F), command.Sense[12], command.Sense[13]);
            throw new ScsiException(sense.ToString(), sense);
        }
    }

    // ---- The commands ----

    /// <summary>READ TOC/PMA/ATIP: format 0 (the table of contents, by sector number), or 5 (CD-Text).</summary>
    public static byte[] ReadToc(SafeFileHandle drive, AlignedBuffer buffer, int format)
    {
        Span<byte> cdb = [0x43, 0, (byte)format, 0, 0, 0, 0, 0, 0, 0];
        // The length first: the first four bytes say how long the whole answer is.
        BinaryPrimitives.WriteUInt16BigEndian(cdb[7..], 4);
        Run(drive, cdb, buffer.Span[..4]);
        var length = Math.Min(BinaryPrimitives.ReadUInt16BigEndian(buffer.Span) + 2, buffer.Length);
        BinaryPrimitives.WriteUInt16BigEndian(cdb[7..], (ushort)length);
        Run(drive, cdb, buffer.Span[..length]);
        return buffer.Span[..length].ToArray();
    }

    /// <summary>READ SUB-CHANNEL: the disc's catalog number (format 2), or a track's ISRC (format 3), from its Q sub-channel.</summary>
    public static byte[] ReadSubChannel(SafeFileHandle drive, AlignedBuffer buffer, int format, int track = 0)
    {
        Span<byte> cdb = [0x42, 0, 0x40, (byte)format, 0, 0, (byte)track, 0, 24, 0];
        Run(drive, cdb, buffer.Span[..24]);
        return buffer.Span[..24].ToArray();
    }

    /// <summary>MODE SENSE (10) of the CD capabilities page (2Ah): whether the drive gives C2 error bits, among others.</summary>
    public static byte[] ModeSenseCapabilities(SafeFileHandle drive, AlignedBuffer buffer)
    {
        Span<byte> cdb = [0x5A, 0x08, 0x2A, 0, 0, 0, 0, 0, 0, 0];
        BinaryPrimitives.WriteUInt16BigEndian(cdb[7..], 64);
        Run(drive, cdb, buffer.Span[..64]);
        return buffer.Span[..64].ToArray();
    }

    /// <summary>READ CD of audio (CD-DA) sectors: their 2,352 bytes, with <paramref name="c2"/> their 294 bytes of C2
    /// error bits after each, and with <paramref name="q"/> 16 bytes of formatted Q sub-channel after those.</summary>
    public static void ReadCd(SafeFileHandle drive, int sector, int count, bool c2, bool q, Span<byte> into)
    {
        Span<byte> cdb = [0xBE, 0x04, 0, 0, 0, 0, 0, 0, 0, (byte)(0x10 | (c2 ? 0x02 : 0)), (byte)(q ? 0x02 : 0), 0];
        BinaryPrimitives.WriteInt32BigEndian(cdb[2..], sector);
        cdb[6] = (byte)(count >> 16);
        cdb[7] = (byte)(count >> 8);
        cdb[8] = (byte)count;
        Run(drive, cdb, into[..(count * (Cd.SectorBytes + (c2 ? Cd.C2Bytes : 0) + (q ? SubChannel.Bytes : 0)))]);
    }

    /// <summary>SET CD SPEED: a reading speed in kilobytes a second, or the fastest (0xFFFF).</summary>
    public static void SetSpeed(SafeFileHandle drive, int? kilobytesPerSecond)
    {
        Span<byte> cdb = [0xBB, 0, 0, 0, 0xFF, 0xFF, 0, 0, 0, 0, 0, 0];
        BinaryPrimitives.WriteUInt16BigEndian(cdb[2..], (ushort)Math.Clamp(kilobytesPerSecond ?? 0xFFFF, 176, 0xFFFF));
        Run(drive, cdb, []);
    }
}

/// <summary>Memory for a drive to read into, aligned as its adapter needs (and to a page, which every adapter takes).</summary>
internal sealed unsafe class AlignedBuffer : IDisposable
{
    private void* memory;

    public AlignedBuffer(int length)
    {
        Length = length;
        memory = System.Runtime.InteropServices.NativeMemory.AlignedAlloc((nuint)length, 4096);
    }

    public int Length { get; }

    public Span<byte> Span => memory is null ? throw new ObjectDisposedException(nameof(AlignedBuffer)) : new(memory, Length);

    public void Dispose()
    {
        if (memory is null) return;
        System.Runtime.InteropServices.NativeMemory.AlignedFree(memory);
        memory = null;
    }
}
