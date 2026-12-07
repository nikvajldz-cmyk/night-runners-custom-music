using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Threading;

internal static class KotoPngDecode
{
    private static ReadOnlySpan<byte> Signature => new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 };

    internal static byte[] Read(string cache, SourceTexture source, CancellationToken token)
    {
        var image = File.ReadAllBytes(KotoSurfaceMaterials.TexturePath(cache, source));
        return Decode(image, source.Width, source.Height, token);
    }

    internal static byte[] Decode(ReadOnlySpan<byte> png, int width, int height, CancellationToken token)
    {
        if (png.Length < 45 || !png.Slice(0, 8).SequenceEqual(Signature) ||
            BinaryPrimitives.ReadInt32BigEndian(png.Slice(8, 4)) != 13 ||
            BinaryPrimitives.ReadUInt32BigEndian(png.Slice(12, 4)) != 0x49484452 ||
            BinaryPrimitives.ReadInt32BigEndian(png.Slice(16, 4)) != width ||
            BinaryPrimitives.ReadInt32BigEndian(png.Slice(20, 4)) != height ||
            png[24] != 8 || png[25] != 6 || png[26] != 0 || png[27] != 0 || png[28] != 0)
            throw new InvalidDataException("Expected original noninterlaced RGBA8 texture data.");

        var stride = checked(width * 4);
        var outputLength = checked(stride * height);
        if (width <= 0 || height <= 0 || outputLength > 64 * 1024 * 1024)
            throw new InvalidDataException("Invalid original streamed texture dimensions.");

        using var data = new MemoryStream(png.Length);
        bool foundEnd = false;
        for (int offset = 33; offset + 12 <= png.Length;)
        {
            token.ThrowIfCancellationRequested();
            int count = BinaryPrimitives.ReadInt32BigEndian(png.Slice(offset, 4));
            if (count < 0 || count > png.Length - offset - 12)
                throw new InvalidDataException("Truncated original PNG texture.");
            var kind = BinaryPrimitives.ReadUInt32BigEndian(png.Slice(offset + 4, 4));
            if (kind == 0x49444154) data.Write(png.Slice(offset + 8, count)); // IDAT
            if (kind == 0x49454e44) // IEND
            {
                foundEnd = count == 0;
                break;
            }
            offset += count + 12;
        }
        if (!foundEnd || data.Length == 0) throw new InvalidDataException("Missing original PNG pixel stream.");
        data.Position = 0;

        using var inflate = new ZLibStream(data, CompressionMode.Decompress);
        var output = new byte[outputLength];
        var scanline = new byte[stride + 1];
        for (int row = 0; row < height; row++)
        {
            token.ThrowIfCancellationRequested();
            ReadExactly(inflate, scanline);
            // PNG is top-down. Unity's native texture row order is bottom-up.
            int offset = (height - 1 - row) * stride;
            RestoreFilteredRow(scanline[0], scanline.AsSpan(1), output, offset, stride, row != 0);
        }
        if (inflate.ReadByte() != -1) throw new InvalidDataException("Unexpected additional PNG image rows.");
        return output;
    }

    private static void ReadExactly(Stream source, Span<byte> target)
    {
        while (!target.IsEmpty)
        {
            int read = source.Read(target);
            if (read == 0) throw new EndOfStreamException("Truncated PNG image rows.");
            target = target.Slice(read);
        }
    }

    private static void RestoreFilteredRow(byte filter, ReadOnlySpan<byte> row, byte[] target, int offset, int stride, bool hasPrevious)
    {
        if (filter == 0)
        {
            row.CopyTo(target.AsSpan(offset, stride));
            return;
        }
        if (filter > 4) throw new InvalidDataException("Invalid original PNG row filter.");
        for (int i = 0; i < stride; i++)
        {
            int left = i >= 4 ? target[offset + i - 4] : 0;
            int above = hasPrevious ? target[offset + stride + i] : 0;
            int diagonal = hasPrevious && i >= 4 ? target[offset + stride + i - 4] : 0;
            int prediction = filter switch
            {
                1 => left,
                2 => above,
                3 => (left + above) / 2,
                _ => Paeth(left, above, diagonal)
            };
            target[offset + i] = unchecked((byte)(row[i] + prediction));
        }
    }

    private static int Paeth(int left, int above, int diagonal)
    {
        int estimate = left + above - diagonal;
        int first = Math.Abs(estimate - left);
        int second = Math.Abs(estimate - above);
        int third = Math.Abs(estimate - diagonal);
        return first <= second && first <= third ? left : second <= third ? above : diagonal;
    }
}
