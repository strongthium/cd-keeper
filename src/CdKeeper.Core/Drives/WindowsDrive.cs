using System.Buffers.Binary;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Strongthium.CdKeeper.Drives;

/// <summary>
/// A real CD drive, opened through Windows (<c>\\.\F:</c>) and spoken to in SCSI (MMC) commands. Each drive has its own
/// handle, buffers and lock, so several are read at once without waiting on each other; on one drive, one command runs
/// at a time.
/// </summary>
public sealed class WindowsDrive : ICdDrive
{
    private const int CommandBytes = 4096;
    private readonly SafeFileHandle handle;
    private readonly Lock gate = new();
    private readonly AlignedBuffer command = new(CommandBytes);
    private readonly AlignedBuffer sectors;
    private Timer? poll;
    private bool? hadMedia;
    private EventHandler? mediaChanged;

    private WindowsDrive(string letter, SafeFileHandle handle, string name, string? serial, bool isVirtual, int maxSectors)
    {
        Letter = letter;
        this.handle = handle;
        Name = name;
        Serial = serial;
        IsVirtual = isVirtual;
        MaxSectorsPerRead = maxSectors;
        sectors = new AlignedBuffer(maxSectors * (Cd.SectorBytes + Cd.C2Bytes + SubChannel.Bytes));
        try
        {
            SupportsC2 = Answers.C2Supported(Scsi.ModeSenseCapabilities(handle, command));
        }
        catch (IOException)
        {
            SupportsC2 = false;
        }
    }

    /// <summary>Opens the drive with this letter (<c>F:</c>). Throws <see cref="IOException"/> when Windows won't open it.</summary>
    public static WindowsDrive Open(string letter)
    {
        letter = letter.TrimEnd('\\').ToUpperInvariant();
        var path = @"\\.\" + letter;
        var handle = Native.CreateFile(path, Native.GenericRead | Native.GenericWrite, Native.ShareRead | Native.ShareWrite, 0, Native.OpenExisting, 0, 0);
        if (handle.IsInvalid)
            throw new IOException($"{letter} couldn't be opened (Windows error {System.Runtime.InteropServices.Marshal.GetLastPInvokeError()}).");
        try
        {
            var (vendor, product, serial, bus) = Identity(handle);
            var name = $"{vendor} {product}".Trim();
            if (name.Length == 0) name = "CD drive";
            // Windows' own virtual buses, and the names the usual disc-image programs give their drives.
            var isVirtual = bus is 0x0E or 0x0F || VirtualNames.Any(v => name.Contains(v, StringComparison.OrdinalIgnoreCase));
            return new WindowsDrive(letter, handle, name, serial, isVirtual, MaxSectors(handle));
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private static readonly string[] VirtualNames = ["Virtual", "Alcohol", "DTSOFT", "Daemon", "MagicISO", "Msft", "PowerISO", "WinCDEmu", "ELBY CLONEDRIVE"];

    /// <summary>Every CD drive Windows has a letter for, opened; virtual ones only when asked for. A drive that won't open
    /// is said in <paramref name="problems"/>.</summary>
    public static List<WindowsDrive> FindAll(bool includeVirtual, List<string>? problems = null)
    {
        var found = new List<WindowsDrive>();
        foreach (var info in DriveInfo.GetDrives())
        {
            if (info.DriveType != DriveType.CDRom) continue;
            try
            {
                var drive = Open(info.Name);
                if (drive.IsVirtual && !includeVirtual) drive.Dispose();
                else found.Add(drive);
            }
            catch (IOException exception)
            {
                problems?.Add(exception.Message);
            }
        }
        return found;
    }

    public string Path => @"\\.\" + Letter;
    public string Letter { get; }
    public string Name { get; }
    public string? Serial { get; }
    public bool IsVirtual { get; }
    public bool SupportsC2 { get; }
    public int MaxSectorsPerRead { get; }

    /// <summary>Raised when a disc goes in or comes out: the drive is asked once a second, only while someone's listening.</summary>
    public event EventHandler? MediaChanged
    {
        add
        {
            lock (gate)
            {
                mediaChanged += value;
                poll ??= new Timer(_ => Poll(), null, TimeSpan.Zero, TimeSpan.FromSeconds(1));
            }
        }
        remove
        {
            lock (gate)
            {
                mediaChanged -= value;
                if (mediaChanged is null)
                {
                    poll?.Dispose();
                    poll = null;
                }
            }
        }
    }

    private int absentAnswers;

    /// <summary>
    /// Asks whether a disc is in. A drive spinning a disc up, or being read by another program (Explorer, AutoPlay),
    /// can answer "not ready" for a moment with the disc in it, so a disc counts as gone only after two "no disc"
    /// answers in a row; "the disc changed" is a disc that's in, and new.
    /// </summary>
    private void Poll()
    {
        bool changed;
        lock (gate)
        {
            if (handle.IsClosed) return;
            var answer = Media();
            if (answer == MediaAnswer.Unknown) return;
            absentAnswers = answer == MediaAnswer.Absent ? absentAnswers + 1 : 0;
            if (answer == MediaAnswer.Absent && absentAnswers < 2 && hadMedia == true) return;
            var has = answer != MediaAnswer.Absent;
            var first = hadMedia is null;
            changed = !first && (hadMedia != has || answer == MediaAnswer.Changed);
            if (changed) leadOut = null;
            hadMedia = has;
        }
        if (changed) mediaChanged?.Invoke(this, EventArgs.Empty);
    }

    private enum MediaAnswer { Present, Changed, Absent, Unknown }

    private unsafe MediaAnswer Media()
    {
        if (Native.DeviceIoControl(handle, Native.IoctlStorageCheckVerify2, null, 0, null, 0, out _, 0)) return MediaAnswer.Present;
        return System.Runtime.InteropServices.Marshal.GetLastPInvokeError() switch
        {
            21 => MediaAnswer.Absent,          // ERROR_NOT_READY: no disc, or not yet ready to read it
            1110 => MediaAnswer.Changed,       // ERROR_MEDIA_CHANGED
            _ => MediaAnswer.Unknown,          // busy, or something else: no answer either way
        };
    }

    public DiscLayout? ReadLayout()
    {
        // A disc just put in takes a few seconds to spin up: the drive says so until it's ready.
        for (var tries = 0; ; tries++)
        {
            try
            {
                lock (gate)
                {
                    var layout = Answers.Toc(Scsi.ReadToc(handle, command, 0));
                    leadOut = layout?.LeadOut;
                    return layout;
                }
            }
            catch (ScsiException exception) when (exception.Sense is { NoMedium: true })
            {
                return null;
            }
            catch (ScsiException exception) when (exception.Sense is { NotReady: true } && tries < 30)
            {
                Thread.Sleep(500);
            }
        }
    }

    public byte[]? ReadCdText()
    {
        byte[] answer;
        try
        {
            lock (gate) answer = Scsi.ReadToc(handle, command, 5);
        }
        catch (ScsiException)
        {
            // Most drives answer a disc without CD-Text with an error rather than nothing.
            return null;
        }
        return answer.Length > 4 ? answer : null;
    }

    public string? ReadCatalog()
    {
        lock (gate) return Answers.CatalogNumber(Scsi.ReadSubChannel(handle, command, 2));
    }

    public string? ReadIsrc(int track)
    {
        lock (gate) return Answers.Isrc(Scsi.ReadSubChannel(handle, command, 3, track));
    }

    /// <summary>Whether the drive sends the Q sub-channel with the audio: assumed until it refuses, then not asked again.</summary>
    public bool SupportsQ { get; private set; } = true;

    /// <summary>How far away a sector is read before reading one again "fresh": further than any drive reads ahead and
    /// keeps, so what comes back is read from the disc again rather than from the drive's cache.</summary>
    private const int CacheDistance = 12_000;

    private int? leadOut;

    public void Read(int sector, int count, Span<byte> audio, Span<byte> c2, Span<byte> q = default, bool fresh = false)
    {
        if (count < 1 || count > MaxSectorsPerRead) throw new ArgumentOutOfRangeException(nameof(count), $"{count} sectors, and {Letter} reads 1 to {MaxSectorsPerRead} at once.");
        if (audio.Length < count * Cd.SectorBytes || (!c2.IsEmpty && c2.Length < count * Cd.C2Bytes) || (!q.IsEmpty && q.Length < count * SubChannel.Bytes))
            throw new ArgumentException("The buffers are too small.");
        var withC2 = !c2.IsEmpty && SupportsC2;
        if (!c2.IsEmpty) c2[..(count * Cd.C2Bytes)].Clear();
        if (!q.IsEmpty) q[..(count * SubChannel.Bytes)].Clear();
        lock (gate)
        {
            if (fresh && (leadOut ?? ReadLayoutLocked()?.LeadOut) is { } end && end > 1)
            {
                // Somewhere far off first: the drive's cache then holds that, not the sector asked for.
                var away = sector + CacheDistance < end ? sector + CacheDistance : Math.Max(0, sector - CacheDistance);
                try
                {
                    Scsi.ReadCd(handle, away, 1, false, false, sectors.Span);
                }
                catch (ScsiException)
                {
                    // Only a way of emptying the cache: a sector there that won't read empties it as well.
                }
            }
            var withQ = !q.IsEmpty && SupportsQ;
            try
            {
                Scsi.ReadCd(handle, sector, count, withC2, withQ, sectors.Span);
            }
            catch (ScsiException exception) when (withQ && exception.Sense is { Key: 5 })
            {
                // An illegal request for the sub-channel with the audio: this drive doesn't send it. Read without.
                SupportsQ = withQ = false;
                ReadOrThrow(sector, count, withC2, false);
            }
            catch (ScsiException exception)
            {
                throw new DriveReadException(sector, $"Sectors {sector} to {sector + count - 1}: {exception.Message}");
            }
            var from = sectors.Span;
            var stride = Cd.SectorBytes + (withC2 ? Cd.C2Bytes : 0) + (withQ ? SubChannel.Bytes : 0);
            for (var i = 0; i < count; i++)
            {
                from.Slice(i * stride, Cd.SectorBytes).CopyTo(audio[(i * Cd.SectorBytes)..]);
                if (withC2) from.Slice(i * stride + Cd.SectorBytes, Cd.C2Bytes).CopyTo(c2[(i * Cd.C2Bytes)..]);
                if (withQ) from.Slice(i * stride + Cd.SectorBytes + (withC2 ? Cd.C2Bytes : 0), SubChannel.Bytes).CopyTo(q[(i * SubChannel.Bytes)..]);
            }
        }
    }

    private void ReadOrThrow(int sector, int count, bool c2, bool q)
    {
        try
        {
            Scsi.ReadCd(handle, sector, count, c2, q, sectors.Span);
        }
        catch (ScsiException exception)
        {
            throw new DriveReadException(sector, $"Sectors {sector} to {sector + count - 1}: {exception.Message}");
        }
    }

    private DiscLayout? ReadLayoutLocked()
    {
        try
        {
            var layout = Answers.Toc(Scsi.ReadToc(handle, command, 0));
            leadOut = layout?.LeadOut;
            return layout;
        }
        catch (ScsiException)
        {
            return null;
        }
    }

    public void SetSpeed(int? kilobytesPerSecond)
    {
        lock (gate) Scsi.SetSpeed(handle, kilobytesPerSecond);
    }

    public unsafe void Eject()
    {
        lock (gate)
        {
            // A program can stop a disc being ejected; letting it go first is what Explorer's Eject does too.
            byte allow = 0;
            Native.DeviceIoControl(handle, Native.IoctlStorageMediaRemoval, &allow, 1, null, 0, out _, 0);
            if (!Native.DeviceIoControl(handle, Native.IoctlStorageEjectMedia, null, 0, null, 0, out _, 0))
                throw new IOException($"{Letter} wouldn't eject (Windows error {System.Runtime.InteropServices.Marshal.GetLastPInvokeError()}).");
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            poll?.Dispose();
            poll = null;
            handle.Dispose();
            command.Dispose();
            sectors.Dispose();
        }
    }

    // ---- What Windows says about the drive ----

    /// <summary>The drive's maker, model and serial number, and the bus it's on (STORAGE_DEVICE_DESCRIPTOR).</summary>
    private static unsafe (string Vendor, string Product, string? Serial, int Bus) Identity(SafeFileHandle handle)
    {
        var answer = Property(handle, Native.StorageDeviceProperty);
        string Text(int offsetAt)
        {
            if (answer.Length < offsetAt + 4) return "";
            var offset = BinaryPrimitives.ReadInt32LittleEndian(answer.AsSpan(offsetAt));
            if (offset <= 0 || offset >= answer.Length) return "";
            var end = Array.IndexOf(answer, (byte)0, offset);
            return Encoding.ASCII.GetString(answer, offset, (end < 0 ? answer.Length : end) - offset).Trim();
        }
        var bus = answer.Length >= 32 ? BinaryPrimitives.ReadInt32LittleEndian(answer.AsSpan(28)) : 0;
        var serial = Text(24);
        return (Text(12), Text(16), serial.Length > 0 ? serial : null, bus);
    }

    /// <summary>How many sectors, with their C2 bits, the drive's adapter moves in one command: its largest transfer, and
    /// what its pages allow, at most 64.</summary>
    private static int MaxSectors(SafeFileHandle handle)
    {
        var answer = Property(handle, Native.StorageAdapterProperty);
        long most = 64 * 1024;
        if (answer.Length >= 16)
        {
            var transfer = BinaryPrimitives.ReadUInt32LittleEndian(answer.AsSpan(8));
            var pages = BinaryPrimitives.ReadUInt32LittleEndian(answer.AsSpan(12));
            if (transfer > 0) most = transfer;
            if (pages > 1) most = Math.Min(most, (pages - 1L) * 4096);
        }
        return (int)Math.Clamp(most / (Cd.SectorBytes + Cd.C2Bytes + SubChannel.Bytes), 1, 64);
    }

    private static unsafe byte[] Property(SafeFileHandle handle, int property)
    {
        var query = new Native.PropertyQuery { PropertyId = property };
        var answer = new byte[1024];
        fixed (byte* output = answer)
        {
            if (!Native.DeviceIoControl(handle, Native.IoctlStorageQueryProperty, &query, sizeof(Native.PropertyQuery), output, answer.Length, out var returned, 0))
                throw new IOException($"Windows wouldn't say what the drive is (error {System.Runtime.InteropServices.Marshal.GetLastPInvokeError()}).");
            return answer[..returned];
        }
    }
}
