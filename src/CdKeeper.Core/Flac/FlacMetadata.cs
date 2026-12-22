using System.Buffers.Binary;
using System.Text;

namespace Strongthium.CdKeeper.Flac;

/// <summary>A FLAC metadata block: its type and its bytes. Each is written with a four-byte header (a bit saying it's the
/// last, seven of type, 24 of length).</summary>
public sealed class MetadataBlock(int type, byte[] data)
{
    public const int StreamInfoType = 0, PaddingType = 1, VorbisCommentType = 4, PictureType = 6;

    public int Type { get; } = type;
    public byte[] Data { get; } = data;

    public void Write(Stream output, bool last)
    {
        Span<byte> header = stackalloc byte[4];
        header[0] = (byte)((last ? 0x80 : 0) | Type);
        header[1] = (byte)(Data.Length >> 16);
        header[2] = (byte)(Data.Length >> 8);
        header[3] = (byte)Data.Length;
        output.Write(header);
        output.Write(Data);
    }

    public static MetadataBlock StreamInfo(byte[] info) => new(StreamInfoType, info);

    /// <summary>Room left for tags and pictures to grow later without the audio being written again.</summary>
    public static MetadataBlock Padding(int bytes) => new(PaddingType, new byte[bytes]);

    /// <summary>
    /// Vorbis comments, FLAC's tags: who wrote the file, then each tag as NAME=value in UTF-8, a tag with several values
    /// (two artists) written once for each. Empty values are left out.
    /// </summary>
    public static MetadataBlock VorbisComment(string vendor, IEnumerable<(string Name, string Value)> tags)
    {
        var fields = tags.Where(t => !string.IsNullOrWhiteSpace(t.Value))
            .Select(t => Encoding.UTF8.GetBytes($"{t.Name.ToUpperInvariant()}={t.Value.Trim()}")).ToList();
        var vendorBytes = Encoding.UTF8.GetBytes(vendor);
        using var data = new MemoryStream();
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(number, (uint)vendorBytes.Length);
        data.Write(number);
        data.Write(vendorBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(number, (uint)fields.Count);
        data.Write(number);
        foreach (var field in fields)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(number, (uint)field.Length);
            data.Write(number);
            data.Write(field);
        }
        return new MetadataBlock(VorbisCommentType, data.ToArray());
    }

    /// <summary>A picture (3 is the front cover), with its type, width, height and colour depth read from the image itself.</summary>
    public static MetadataBlock Picture(byte[] image, int pictureType = 3, string description = "")
    {
        var (mime, width, height, depth) = ImageInfo.Of(image);
        var mimeBytes = Encoding.ASCII.GetBytes(mime);
        var descriptionBytes = Encoding.UTF8.GetBytes(description);
        var data = new byte[32 + mimeBytes.Length + descriptionBytes.Length + image.Length];
        var at = 0;
        void Number(uint value)
        {
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(at), value);
            at += 4;
        }
        Number((uint)pictureType);
        Number((uint)mimeBytes.Length);
        mimeBytes.CopyTo(data, at);
        at += mimeBytes.Length;
        Number((uint)descriptionBytes.Length);
        descriptionBytes.CopyTo(data, at);
        at += descriptionBytes.Length;
        Number((uint)width);
        Number((uint)height);
        Number((uint)depth);
        Number(0);   // colours: only for indexed images
        Number((uint)image.Length);
        image.CopyTo(data, at);
        return new MetadataBlock(PictureType, data);
    }

    /// <summary>What a picture block shows, what it's called, and the image itself.</summary>
    public static (int Type, string Description, byte[] Image) ReadPicture(byte[] data)
    {
        var at = 0;
        int Number()
        {
            var value = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(at));
            at += 4;
            return value;
        }
        var type = Number();
        var mime = Number();
        at += mime;
        var length = Number();
        var description = Encoding.UTF8.GetString(data, at, length);
        at += length + 16;
        var size = Number();
        return (type, description, data.AsSpan(at, size).ToArray());
    }

    /// <summary>The tags of a Vorbis comment block, as name and value, names in capitals.</summary>
    public static List<(string Name, string Value)> ReadVorbisComment(byte[] data, out string vendor)
    {
        var at = 0;
        uint Number()
        {
            var value = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at));
            at += 4;
            return value;
        }
        var vendorLength = (int)Number();
        vendor = Encoding.UTF8.GetString(data, at, vendorLength);
        at += vendorLength;
        var count = Number();
        var tags = new List<(string, string)>();
        for (var i = 0; i < count; i++)
        {
            var length = (int)Number();
            var field = Encoding.UTF8.GetString(data, at, length);
            at += length;
            var equals = field.IndexOf('=');
            if (equals > 0) tags.Add((field[..equals].ToUpperInvariant(), field[(equals + 1)..]));
        }
        return tags;
    }
}

/// <summary>What kind of image a file is, and its size, from its first bytes: JPEG and PNG, which covers are.</summary>
public static class ImageInfo
{
    public static (string Mime, int Width, int Height, int Depth) Of(ReadOnlySpan<byte> image)
    {
        // PNG: the signature, then IHDR with width, height, bit depth and colour type.
        if (image.Length >= 26 && image[..8].SequenceEqual((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]))
        {
            var channels = image[25] switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => 3 };
            return ("image/png", BinaryPrimitives.ReadInt32BigEndian(image[16..]), BinaryPrimitives.ReadInt32BigEndian(image[20..]), image[24] * channels);
        }
        // JPEG: markers until a start of frame (C0 to CF, but for C4, C8 and CC), which holds height, width and components.
        if (image.Length > 4 && image[0] == 0xFF && image[1] == 0xD8)
        {
            var at = 2;
            while (at + 9 < image.Length)
            {
                if (image[at] != 0xFF)
                {
                    at++;
                    continue;
                }
                var marker = image[at + 1];
                if (marker is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7) || marker == 0xFF)
                {
                    at += marker == 0xFF ? 1 : 2;
                    continue;
                }
                var length = BinaryPrimitives.ReadUInt16BigEndian(image[(at + 2)..]);
                if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                    return ("image/jpeg", BinaryPrimitives.ReadUInt16BigEndian(image[(at + 7)..]), BinaryPrimitives.ReadUInt16BigEndian(image[(at + 5)..]), image[at + 4] * image[at + 9]);
                at += 2 + length;
            }
            return ("image/jpeg", 0, 0, 24);
        }
        return ("image/", 0, 0, 0);
    }
}
