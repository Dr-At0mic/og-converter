using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace OgConverter.Services
{
    /// <summary>
    /// Reads the edit lists of MP4 and MOV files. Trimming a video without re-encoding often leaves the cut part in the
    /// file and only tells players to skip it, so copying the streams would pass it on (and in an MKV, show it again).
    /// </summary>
    public static class Mp4Edits
    {
        /// <summary>More than encoders hide at the start of an untrimmed video (reordered frames, audio priming).</summary>
        private const double ToleranceSeconds = 0.25;

        private const int MaxHeaderBytes = 256 * 1024 * 1024;

        /// <summary>
        /// True when the file holds picture or sound that players skip, or when its header can't be read. False for other
        /// kinds of files.
        /// </summary>
        public static bool HidesContent(string path)
        {
            using var file = File.OpenRead(path);
            Span<byte> head = stackalloc byte[16];
            bool first = true;
            while (file.Position + 8 <= file.Length)
            {
                long start = file.Position;
                file.ReadExactly(head[..8]);
                long size = BinaryPrimitives.ReadUInt32BigEndian(head);
                string type = Encoding.ASCII.GetString(head.Slice(4, 4));
                if (first && type is not ("ftyp" or "moov" or "mdat" or "wide" or "free" or "skip" or "pnot")) return false;
                first = false;

                int headerLength = 8;
                if (size == 1)
                {
                    if (file.Position + 8 > file.Length) return true;
                    file.ReadExactly(head.Slice(8, 8));
                    size = BinaryPrimitives.ReadInt64BigEndian(head.Slice(8, 8));
                    headerLength = 16;
                }
                else if (size == 0)
                {
                    size = file.Length - start; // up to the end of the file
                }
                if (size < headerLength || size > file.Length - start) return true;

                if (type == "moov")
                {
                    if (size > MaxHeaderBytes) return true;
                    byte[] movie = new byte[size - headerLength];
                    file.ReadExactly(movie);
                    try
                    {
                        return MovieHidesContent(movie);
                    }
                    catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or OverflowException or InvalidDataException)
                    {
                        return true;
                    }
                }
                file.Position = start + size;
            }
            return true;
        }

        private static bool MovieHidesContent(ReadOnlySpan<byte> movie)
        {
            var header = Find(movie, "mvhd");
            double movieScale = U32(header, header[0] == 1 ? 20 : 12);
            for (int pos = 0; Next(movie, ref pos, out string type, out var track);)
            {
                if (type == "trak" && TrackHidesContent(track, movieScale)) return true;
            }
            return false;
        }

        private static bool TrackHidesContent(ReadOnlySpan<byte> track, double movieScale)
        {
            var edits = Find(Find(track, "edts"), "elst");
            if (edits.IsEmpty) return false;
            var media = Find(Find(track, "mdia"), "mdhd");
            bool longMedia = media[0] == 1, longEdits = edits[0] == 1;
            double mediaSeconds = (longMedia ? U64(media, 24) : U32(media, 16)) / (double)U32(media, longMedia ? 20 : 12);

            int count = checked((int)U32(edits, 4)), entrySize = longEdits ? 20 : 12, played = 0;
            double playedSeconds = 0;
            for (int i = 0; i < count; i++)
            {
                var entry = edits.Slice(checked(8 + i * entrySize), entrySize);
                long mediaTime = longEdits ? (long)U64(entry, 8) : (int)U32(entry, 4);
                if (mediaTime < 0) continue; // an empty edit: the track only starts later
                ulong length = longEdits ? U64(entry, 0) : U32(entry, 0);
                // No length (files written in fragments): everything from that point on
                playedSeconds += length > 0 ? length / movieScale : mediaSeconds - mediaTime / (double)U32(media, longMedia ? 20 : 12);
                played++;
            }
            return played > 1 || !(mediaSeconds - playedSeconds <= ToleranceSeconds);
        }

        private static uint U32(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt32BigEndian(b[at..]);
        private static ulong U64(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt64BigEndian(b[at..]);

        /// <summary>The content of the first box of a type, or nothing when there is none.</summary>
        private static ReadOnlySpan<byte> Find(ReadOnlySpan<byte> boxes, string wanted)
        {
            for (int pos = 0; Next(boxes, ref pos, out string type, out var content);) if (type == wanted) return content;
            return default;
        }

        private static bool Next(ReadOnlySpan<byte> boxes, scoped ref int pos, out string type, out ReadOnlySpan<byte> content)
        {
            type = "";
            content = default;
            if (pos + 8 > boxes.Length) return false;
            long size = U32(boxes, pos);
            if (size == 0) return false; // QuickTime ends some lists with a zero
            int headerLength = 8;
            if (size == 1)
            {
                size = checked((long)U64(boxes, pos + 8));
                headerLength = 16;
            }
            if (size < headerLength || size > boxes.Length - pos) throw new InvalidDataException("Damaged MP4 header.");
            type = Encoding.ASCII.GetString(boxes.Slice(pos + 4, 4));
            content = boxes.Slice(pos + headerLength, (int)size - headerLength);
            pos += (int)size;
            return true;
        }
    }
}
