using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ICSharpCode.SharpZipLib.Checksum;
using OgConverter.Models;
using OgConverter.Services;

namespace OgConverter.Tests
{
    /// <summary>
    /// Remove EXIF: pictures of every kind get a marker planted in their metadata (camera, GPS, comments), which must be
    /// gone afterwards with the pixels and the orientation unchanged.
    /// </summary>
    public static class MetadataVerification
    {
        private const string Secret = "SECRET-PLACE";
        private static readonly byte[] SecretBytes = Encoding.ASCII.GetBytes(Secret);

        public static async Task RunAsync(ConversionEngine engine, AppSettings settings, string tempDir, string testPng)
        {
            Console.WriteLine("[27] Remove EXIF");
            string dir = Path.Combine(tempDir, "metadata");
            Directory.CreateDirectory(dir);
            var picture = ImageCodec.TryLoad(testPng, applyOrientation: false, maxDimension: 0)!.Bitmap;
            byte[] exif = JpegExif.Build(6, (JpegExif.MakeTag, Secret), (JpegExif.ArtistTag, Secret));

            byte[] Encode(ImageEncoding encoding)
            {
                using var ms = new MemoryStream();
                Platform.Images.Encode(picture, ms, encoding);
                return ms.ToArray();
            }

            string jpg = Path.Combine(dir, "photo.jpg");
            File.WriteAllBytes(jpg, JpegExif.Insert(Encode(ImageEncoding.Jpeg(90)), exif));
            byte[] cleanJpg = await CheckAsync(engine, settings, jpg);
            if (JpegExif.ReadOrientation(JpegExif.Read(cleanJpg)) != 6) throw new Exception("Remove EXIF lost the JPEG's orientation");

            string png = Path.Combine(dir, "photo.png");
            File.WriteAllBytes(png, WithPngMetadata(Encode(ImageEncoding.Png()), exif[6..]));
            byte[] cleanPng = await CheckAsync(engine, settings, png);
            if (IndexOf(cleanPng, exif[6..32]) < 0 && IndexOf(cleanPng, JpegExif.Build(6)[6..]) < 0) throw new Exception("Remove EXIF lost the PNG's orientation");

            string tiff = Path.Combine(dir, "photo.tiff");
            File.WriteAllBytes(tiff, WithTiffMetadata(Encode(ImageEncoding.Tiff())));
            await CheckAsync(engine, settings, tiff);

            await CheckMadeUpTiffsAsync(engine, settings, dir);

            string gif = Path.Combine(dir, "photo.gif");
            byte[] plainGif = Encode(ImageEncoding.Gif());
            File.WriteAllBytes(gif, plainGif[..^1].Concat(new byte[] { 0x21, 0xFE, (byte)SecretBytes.Length }).Concat(SecretBytes).Concat(new byte[] { 0, 0x3B }).ToArray());
            await CheckAsync(engine, settings, gif);

            if (engine.FFmpegPath == null)
            {
                Console.WriteLine("     (FFmpeg missing: skipping WebP metadata)");
                return;
            }
            string webp = Path.Combine(dir, "photo.webp");
            await MediaToolkit.RunAsync(engine.FFmpegPath, new[] { "-i", testPng, "-c:v", "libwebp", webp });
            File.WriteAllBytes(webp, WithWebPMetadata(File.ReadAllBytes(webp), picture.Width, picture.Height, exif[6..]));
            await CheckAsync(engine, settings, webp, engine.FFmpegPath);
        }

        /// <summary>
        /// TIFFs made to cause trouble: directories nested 300,000 deep, 60,000 entries pointing at the same 20 MB, and a
        /// BigTIFF, which must be refused rather than reported as cleaned.
        /// </summary>
        private static async Task CheckMadeUpTiffsAsync(ConversionEngine engine, AppSettings settings, string dir)
        {
            static byte[] Build(Action<BinaryWriter> write)
            {
                using var ms = new MemoryStream();
                using var w = new BinaryWriter(ms);
                w.Write("II*\0"u8);
                w.Write(8);
                write(w);
                return ms.ToArray();
            }
            static void Entry(BinaryWriter w, int tag, int type, int count, int value)
            {
                w.Write((ushort)tag);
                w.Write((ushort)type);
                w.Write(count);
                w.Write(value);
            }
            static byte[] Nested(int tag) => Build(w =>
            {
                for (int i = 0, at = 8; i < 300_000; i++, at += 18)
                {
                    w.Write((ushort)1);
                    Entry(w, tag, 4, 1, i < 299_999 ? at + 18 : 0);
                    w.Write(0);
                }
            });
            static byte[] Overlapping(int tag, int type, int count) => Build(w =>
            {
                w.Write((ushort)60_000);
                for (int i = 0; i < 60_000; i++) Entry(w, tag, type, count, 8 + 2 + 60_000 * 12 + 4);
                w.Write(0);
                w.Write(new byte[20_000_000]);
            });

            var files = new (string Name, byte[] Data, bool Refused)[]
            {
                ("nested", Nested(0x014A), false), ("nested_exif", Nested(0x8769), false),
                ("overlapping", Overlapping(0x010E, 2, 20_000_000), true), ("overlapping_pages", Overlapping(0x014A, 4, 5_000_000), true),
                ("big", "II+\0"u8.ToArray().Concat(new byte[40]).Concat(SecretBytes).ToArray(), true)
            };
            foreach (var (name, data, refused) in files)
            {
                string src = Path.Combine(dir, name + ".tiff");
                File.WriteAllBytes(src, data);
                var item = FormatRegistry.GetWheelItems(src, WheelMode.Tools).First(i => i.Id == "tool_strip_meta");
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var job = await engine.ExecuteAsync(src, item, settings);
                Console.WriteLine($"     Made-up TIFF {name,-17} Success={job.IsSuccess} {clock.ElapsedMilliseconds} ms {job.ErrorMessage}");
                if (job.IsSuccess == refused || clock.ElapsedMilliseconds > 10_000) throw new Exception($"Remove EXIF on the made-up TIFF '{name}': Success={job.IsSuccess} after {clock.ElapsedMilliseconds} ms");
                File.Delete(src);
            }
        }

        /// <summary>Runs Remove EXIF and returns the cleaned file. With <paramref name="ffmpeg"/>, that decodes the pixels to compare.</summary>
        private static async Task<byte[]> CheckAsync(ConversionEngine engine, AppSettings settings, string src, string? ffmpeg = null)
        {
            string ext = Path.GetExtension(src);
            if (IndexOf(File.ReadAllBytes(src), SecretBytes) < 0) throw new Exception($"The {ext} test picture has no metadata to remove");
            var before = await PixelsAsync(src, ffmpeg);

            var item = FormatRegistry.GetWheelItems(src, WheelMode.Tools).First(i => i.Id == "tool_strip_meta");
            var job = await engine.ExecuteAsync(src, item, settings);
            bool leaked = job.IsSuccess && IndexOf(File.ReadAllBytes(job.TargetPath), SecretBytes) >= 0;
            Console.WriteLine($"     Remove EXIF {ext,-5} Success={job.IsSuccess} metadata left={leaked} {job.ErrorMessage}");
            if (!job.IsSuccess) throw new Exception($"Remove EXIF {ext} failed: {job.ErrorMessage}");
            if (leaked) throw new Exception($"Remove EXIF left the metadata in the {ext}");
            var after = await PixelsAsync(job.TargetPath, ffmpeg);
            if (!before.SequenceEqual(after)) throw new Exception($"Remove EXIF changed the {ext} pixels");
            return File.ReadAllBytes(job.TargetPath);
        }

        private static async Task<byte[]> PixelsAsync(string path, string? ffmpeg)
        {
            string? temp = ffmpeg != null ? path + ".decoded.png" : null;
            if (temp != null) await MediaToolkit.RunAsync(ffmpeg!, new[] { "-i", path, temp });
            var image = ImageCodec.TryLoad(temp ?? path, applyOrientation: false, maxDimension: 0) ?? throw new Exception($"Can't decode {Path.GetFileName(path)}");
            return Platform.Images.ToBgra(image.Bitmap).Pixels;
        }

        private static int IndexOf(byte[] data, byte[] value) => data.AsSpan().IndexOf(value);

        /// <summary>A text chunk and an EXIF chunk right after the PNG's header chunk.</summary>
        private static byte[] WithPngMetadata(byte[] png, byte[] tiffBlock)
        {
            const int afterHeader = 8 + 25;
            return png[..afterHeader].Concat(PngChunk("tEXt", Encoding.ASCII.GetBytes("Comment\0" + Secret))).Concat(PngChunk("eXIf", tiffBlock)).Concat(png[afterHeader..]).ToArray();
        }

        private static byte[] PngChunk(string type, byte[] data)
        {
            byte[] chunk = new byte[12 + data.Length];
            BinaryPrimitives.WriteInt32BigEndian(chunk, data.Length);
            Encoding.ASCII.GetBytes(type).CopyTo(chunk, 4);
            data.CopyTo(chunk, 8);
            var crc = new Crc32();
            crc.Update(new ArraySegment<byte>(chunk, 4, 4 + data.Length));
            BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(8 + data.Length), (uint)crc.Value);
            return chunk;
        }

        /// <summary>The simple WebP in the extended container, with an EXIF and an XMP chunk.</summary>
        private static byte[] WithWebPMetadata(byte[] webp, int width, int height, byte[] tiffBlock)
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            void Chunk(string type, byte[] data)
            {
                w.Write(Encoding.ASCII.GetBytes(type));
                w.Write(data.Length);
                w.Write(data);
                if (data.Length % 2 == 1) w.Write((byte)0);
            }
            w.Write(Encoding.ASCII.GetBytes("RIFF\0\0\0\0WEBP"));
            // An opaque test picture: only the EXIF (0x08) and XMP (0x04) flags are set
            Chunk("VP8X", new byte[] { 0x0C, 0, 0, 0, (byte)(width - 1), (byte)((width - 1) >> 8), 0, (byte)(height - 1), (byte)((height - 1) >> 8), 0 });
            string first = Encoding.ASCII.GetString(webp, 12, 4);
            int start = first == "VP8X" ? 12 + 18 : 12;
            w.Write(webp, start, webp.Length - start);
            Chunk("EXIF", tiffBlock);
            Chunk("XMP ", Encoding.ASCII.GetBytes($"<x:xmpmeta>{Secret}</x:xmpmeta>"));
            byte[] result = ms.ToArray();
            BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(4), result.Length - 8);
            return result;
        }

        /// <summary>The TIFF with a copy of its directory at the end that also holds a camera make and a GPS directory.</summary>
        private static byte[] WithTiffMetadata(byte[] tiff)
        {
            if (tiff[0] != 'I') throw new Exception("Expected a little-endian test TIFF");
            int ifd = BinaryPrimitives.ReadInt32LittleEndian(tiff.AsSpan(4));
            int count = BinaryPrimitives.ReadUInt16LittleEndian(tiff.AsSpan(ifd));
            var entries = Enumerable.Range(0, count).Select(i => tiff.AsSpan(ifd + 2 + i * 12, 12).ToArray()).ToList();

            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write(tiff);
            if (ms.Length % 2 == 1) w.Write((byte)0);

            byte[] Entry(int tag, int type, int length, int value)
            {
                byte[] e = new byte[12];
                BinaryPrimitives.WriteUInt16LittleEndian(e, (ushort)tag);
                BinaryPrimitives.WriteUInt16LittleEndian(e.AsSpan(2), (ushort)type);
                BinaryPrimitives.WriteInt32LittleEndian(e.AsSpan(4), length);
                BinaryPrimitives.WriteInt32LittleEndian(e.AsSpan(8), value);
                return e;
            }

            int make = (int)ms.Length;
            w.Write(SecretBytes);
            int area = (int)ms.Length;
            w.Write(SecretBytes);
            int gps = (int)ms.Length;
            w.Write((ushort)1);
            w.Write(Entry(0x001C, 7, SecretBytes.Length, area)); // GPSAreaInformation
            w.Write(0);

            entries.RemoveAll(e => BinaryPrimitives.ReadUInt16LittleEndian(e) is 0x010F or 0x8825);
            entries.Add(Entry(0x010F, 2, SecretBytes.Length, make));
            entries.Add(Entry(0x8825, 4, 1, gps));
            int newIfd = (int)ms.Length;
            w.Write((ushort)entries.Count);
            foreach (byte[] e in entries.OrderBy(e => BinaryPrimitives.ReadUInt16LittleEndian(e))) w.Write(e);
            w.Write(0);
            byte[] result = ms.ToArray();
            BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(4), newIfd);
            return result;
        }
    }
}
