using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ICSharpCode.SharpZipLib.Checksum;

namespace OgConverter.Services
{
    /// <summary>
    /// Removes metadata (EXIF incl. GPS, XMP, IPTC, comments) from picture files at byte level: the compressed image data
    /// is copied unchanged, so nothing is re-encoded. Color profiles and the orientation are kept, so the picture looks
    /// the same. FFmpeg can't do this: with <c>-c copy</c> it passes a whole JPEG, WebP or TIFF through, metadata included.
    /// </summary>
    public static class ImageMetadata
    {
        /// <summary>
        /// Writes <paramref name="src"/> without its metadata to <paramref name="dst"/>. The kind of file is read from its
        /// contents, not its extension. False (nothing written) for formats this class doesn't know.
        /// </summary>
        public static bool TryStrip(string src, string dst)
        {
            byte[] b = File.ReadAllBytes(src);
            if (b.Length > 2 && b[0] == 0xFF && b[1] == 0xD8)
            {
                ImageCodec.StripJpegMetadata(src, dst);
                return true;
            }

            if (Matches(b, 0, "II+\0") || Matches(b, 0, "MM\0+"))
            {
                // FFmpeg would pass the whole file through, metadata included
                throw new InvalidOperationException("This is a BigTIFF picture. Its metadata can't be removed.");
            }

            byte[]? clean;
            try
            {
                clean = Matches(b, 0, "\u0089PNG\r\n\u001a\n") ? StripPng(b)
                      : Matches(b, 0, "RIFF") && Matches(b, 8, "WEBP") ? StripWebP(b)
                      : Matches(b, 0, "GIF8") ? StripGif(b)
                      : Matches(b, 0, "II*\0") || Matches(b, 0, "MM\0*") ? new TiffCleaner(b).Clean()
                      : null;
            }
            catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or OverflowException or InvalidDataException)
            {
                // A length or offset pointing outside the file
                throw new InvalidOperationException("This picture is damaged, so its metadata can't be removed.", ex);
            }
            if (clean == null) return false;
            File.WriteAllBytes(dst, clean);
            return true;
        }

        private static bool Matches(byte[] b, int offset, string text)
        {
            if (offset + text.Length > b.Length) return false;
            for (int i = 0; i < text.Length; i++) if (b[offset + i] != text[i]) return false;
            return true;
        }

        /// <summary>
        /// An EXIF block (TIFF data, with or without the "Exif\0\0" header) holding only the picture's orientation, or
        /// null when the picture isn't turned.
        /// </summary>
        private static byte[]? OrientationOnly(ReadOnlySpan<byte> exif)
        {
            byte[] block = exif.StartsWith("Exif\0\0"u8) ? exif.ToArray() : [.. "Exif\0\0"u8, .. exif];
            int orientation = JpegExif.ReadOrientation(block);
            return orientation == 1 ? null : JpegExif.Build(orientation)[6..];
        }

        // ---------- PNG ----------

        private static byte[] StripPng(byte[] b)
        {
            using var output = new MemoryStream(b.Length);
            output.Write(b, 0, 8);
            for (int pos = 8; pos < b.Length;)
            {
                int length = checked((int)BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(pos)));
                string type = Encoding.ASCII.GetString(b, pos + 4, 4);
                var chunk = b.AsSpan(pos, checked(length + 12));

                if (type == "eXIf")
                {
                    if (OrientationOnly(chunk.Slice(8, length)) is { } exif) WritePngChunk(output, type, exif);
                }
                // Text chunks also carry XMP and ImageMagick's "Raw profile type exif"
                else if (type is not ("tEXt" or "zTXt" or "iTXt" or "tIME"))
                {
                    output.Write(chunk);
                }
                pos += chunk.Length;
                if (type == "IEND") break; // anything after the end isn't part of the picture
            }
            return output.ToArray();
        }

        private static void WritePngChunk(Stream output, string type, byte[] data)
        {
            byte[] chunk = new byte[12 + data.Length];
            BinaryPrimitives.WriteInt32BigEndian(chunk, data.Length);
            Encoding.ASCII.GetBytes(type).CopyTo(chunk, 4);
            data.CopyTo(chunk, 8);
            var crc = new Crc32();
            crc.Update(new ArraySegment<byte>(chunk, 4, 4 + data.Length));
            BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(8 + data.Length), (uint)crc.Value);
            output.Write(chunk);
        }

        // ---------- WebP ----------

        private static byte[] StripWebP(byte[] b)
        {
            const byte exifFlag = 0x08, xmpFlag = 0x04;
            using var output = new MemoryStream(b.Length);
            output.Write(b, 0, 12);
            int flagsAt = -1;
            bool turned = false;

            int end = Math.Min(b.Length, checked(8 + (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(4))));
            for (int pos = 12; pos + 8 <= end;)
            {
                int length = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(pos + 4)));
                string type = Encoding.ASCII.GetString(b, pos, 4);
                var data = b.AsSpan(pos + 8, length);
                if (type == "EXIF")
                {
                    if (OrientationOnly(data) is { } exif)
                    {
                        WriteWebPChunk(output, type, exif);
                        turned = true;
                    }
                }
                else if (type != "XMP ")
                {
                    if (type == "VP8X") flagsAt = (int)output.Length + 8;
                    WriteWebPChunk(output, type, data);
                }
                pos = checked(pos + 8 + length + (length & 1));
            }

            byte[] clean = output.ToArray();
            BinaryPrimitives.WriteInt32LittleEndian(clean.AsSpan(4), clean.Length - 8);
            if (flagsAt >= 0) clean[flagsAt] = (byte)(clean[flagsAt] & ~(exifFlag | xmpFlag) | (turned ? exifFlag : 0));
            return clean;
        }

        private static void WriteWebPChunk(Stream output, string type, ReadOnlySpan<byte> data)
        {
            Span<byte> length = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(length, data.Length);
            output.Write(Encoding.ASCII.GetBytes(type));
            output.Write(length);
            output.Write(data);
            if (data.Length % 2 == 1) output.WriteByte(0);
        }

        // ---------- GIF ----------

        /// <summary>Drops comments and the XMP block; the animation, loop count and color profile blocks stay.</summary>
        private static byte[] StripGif(byte[] b)
        {
            static int ColorTable(byte flags) => (flags & 0x80) != 0 ? 3 << ((flags & 7) + 1) : 0;
            int SkipBlocks(int at)
            {
                while (b[at] != 0) at += b[at] + 1;
                return at + 1;
            }

            using var output = new MemoryStream(b.Length);
            int pos = 13 + ColorTable(b[10]);
            output.Write(b, 0, pos);
            while (pos < b.Length)
            {
                int start = pos;
                switch (b[pos])
                {
                    case 0x21: // extension
                        pos = SkipBlocks(pos + 2);
                        if (b[start + 1] != 0xFE && !Matches(b, start + 3, "XMP Data")) output.Write(b, start, pos - start);
                        break;
                    case 0x2C: // a frame: descriptor, its color table, LZW code size, data
                        pos = SkipBlocks(pos + 10 + ColorTable(b[pos + 9]) + 1);
                        output.Write(b, start, pos - start);
                        break;
                    case 0x3B:
                        output.WriteByte(0x3B);
                        return output.ToArray();
                    default:
                        throw new InvalidOperationException("This GIF is damaged, so its metadata can't be removed.");
                }
            }
            return output.ToArray();
        }

        // ---------- TIFF ----------

        /// <summary>
        /// Takes the metadata tags out of every directory (page) and blanks what they pointed to. Everything else stays at
        /// its place in the file, because tags refer to the pixels by offset.
        /// </summary>
        private sealed class TiffCleaner
        {
            private const int SubIfds = 0x014A, ExifIfd = 0x8769, GpsIfd = 0x8825, InteropIfd = 0xA005;

            private static readonly HashSet<int> MetadataTags = new()
            {
                0x010D, 0x010E, 0x010F, 0x0110, // document name, description, camera make and model
                0x0131, 0x0132, 0x013B, 0x013C, // software, date, artist, computer
                0x02BC, 0x83BB, 0x8649, 0x8298, // XMP, IPTC, Photoshop, copyright
                0x9C9B, 0x9C9C, 0x9C9D, 0x9C9E, 0x9C9F, // Windows' title, comment, author, keywords, subject
                ExifIfd, GpsIfd, InteropIfd
            };

            private static readonly int[] TypeSizes = { 0, 1, 1, 2, 4, 8, 1, 1, 2, 4, 8, 4, 8, 4 };

            private readonly byte[] _b;
            private readonly bool _big;
            private readonly HashSet<int> _seen = new();
            /// <summary>Directories still to do. A list, not recursion: a made-up file can nest them without end.</summary>
            private readonly Stack<(int Ifd, bool Erase)> _pending = new();
            private long _work;

            public TiffCleaner(byte[] tiff)
            {
                _b = tiff;
                _big = tiff[0] == 'M';
            }

            public byte[] Clean()
            {
                _pending.Push((U32(4), false));
                while (_pending.TryPop(out var next))
                {
                    if (next.Erase) EraseDirectory(next.Ifd);
                    else CleanDirectories(next.Ifd);
                }
                return _b;
            }

            /// <summary>
            /// Counts the bytes gone through. A real file's parts don't overlap, so this stays below the file's size; one
            /// that points at the same area over and over would take hours.
            /// </summary>
            private void Count(int bytes)
            {
                _work += bytes;
                if (_work > 4L * _b.Length + 4096) throw new InvalidDataException("Overlapping TIFF data.");
            }

            private int U16(int at) => _big ? BinaryPrimitives.ReadUInt16BigEndian(_b.AsSpan(at)) : BinaryPrimitives.ReadUInt16LittleEndian(_b.AsSpan(at));
            private int U32(int at) => checked((int)(_big ? BinaryPrimitives.ReadUInt32BigEndian(_b.AsSpan(at)) : BinaryPrimitives.ReadUInt32LittleEndian(_b.AsSpan(at))));

            /// <summary>Bytes of an entry's value, and where they are: in the entry itself when they fit in four.</summary>
            private (int At, int Length) Value(int entry)
            {
                int type = U16(entry + 2);
                int length = checked((type < TypeSizes.Length ? TypeSizes[type] : 1) * U32(entry + 4));
                return (length <= 4 ? entry + 8 : U32(entry + 8), length);
            }

            /// <summary>A directory and the ones chained after it (further pages).</summary>
            private void CleanDirectories(int ifd)
            {
                while (ifd != 0 && _seen.Add(ifd))
                {
                    int count = U16(ifd), kept = 0;
                    Count(2 + count * 12);
                    int next = U32(ifd + 2 + count * 12);
                    for (int i = 0; i < count; i++)
                    {
                        int entry = ifd + 2 + i * 12, tag = U16(entry);
                        if (MetadataTags.Contains(tag))
                        {
                            Blank(entry, tag);
                            continue;
                        }
                        if (tag == SubIfds)
                        {
                            var (at, length) = Value(entry);
                            Count(length);
                            for (int o = 0; o + 4 <= length; o += 4) _pending.Push((U32(at + o), false));
                        }
                        if (kept != i) _b.AsSpan(entry, 12).CopyTo(_b.AsSpan(ifd + 2 + kept * 12));
                        kept++;
                    }

                    if (kept < count)
                    {
                        // Shorter directory: the link to the next one moves up, and the freed space is cleared
                        int link = ifd + 2 + kept * 12;
                        _b.AsSpan(link, (count - kept) * 12 + 4).Clear();
                        if (_big)
                        {
                            BinaryPrimitives.WriteUInt16BigEndian(_b.AsSpan(ifd), (ushort)kept);
                            BinaryPrimitives.WriteInt32BigEndian(_b.AsSpan(link), next);
                        }
                        else
                        {
                            BinaryPrimitives.WriteUInt16LittleEndian(_b.AsSpan(ifd), (ushort)kept);
                            BinaryPrimitives.WriteInt32LittleEndian(_b.AsSpan(link), next);
                        }
                    }
                    ifd = next;
                }
            }

            /// <summary>Clears a whole EXIF or GPS directory with everything its entries point to.</summary>
            private void EraseDirectory(int ifd)
            {
                if (ifd == 0 || !_seen.Add(ifd)) return;
                int count = U16(ifd);
                Count(2 + count * 12);
                for (int i = 0; i < count; i++) Blank(ifd + 2 + i * 12, U16(ifd + 2 + i * 12));
                _b.AsSpan(ifd, 2 + count * 12).Clear();
            }

            /// <summary>Clears an entry's value; the EXIF and GPS directories it points to are erased later.</summary>
            private void Blank(int entry, int tag)
            {
                if (tag is ExifIfd or GpsIfd or InteropIfd) _pending.Push((U32(entry + 8), true));
                var (at, length) = Value(entry);
                Count(length);
                _b.AsSpan(at, length).Clear();
            }
        }
    }
}
