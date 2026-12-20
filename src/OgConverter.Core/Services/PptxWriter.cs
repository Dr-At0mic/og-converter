using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace OgConverter.Services
{
    /// <summary>
    /// Builds a .pptx with one full-slide picture per page. A blank PowerPoint presentation is embedded in the assembly:
    /// it supplies the master, layouts, theme and package properties, so the result opens in PowerPoint, LibreOffice and
    /// Google Slides without Microsoft Office or LibreOffice installed on this PC. The pictures are laid out in Core and
    /// the file is a plain ZIP package, so Windows and Linux produce the same deck.
    /// </summary>
    public static class PptxWriter
    {
        private const string TemplateResource = "OgConverter.Assets.blank.pptx";
        private const string BlankLayoutTarget = "../slideLayouts/slideLayout7.xml"; // type="blank" in the template
        private const string SlideContentType = "application/vnd.openxmlformats-officedocument.presentationml.slide+xml";
        private const string SlideRelationship = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slide";
        private const string ImageRelationship = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";
        private const string LayoutRelationship = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideLayout";

        private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
        private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private static readonly XNamespace ContentTypes = "http://schemas.openxmlformats.org/package/2006/content-types";
        private static readonly XNamespace Relationships = "http://schemas.openxmlformats.org/package/2006/relationships";
        private static readonly XNamespace ExtendedProperties = "http://schemas.openxmlformats.org/officeDocument/2006/extended-properties";
        private static readonly XNamespace CoreProperties = "http://purl.org/dc/elements/1.1/";
        private static readonly XNamespace Terms = "http://purl.org/dc/terms/";

        // PowerPoint accepts 1–56 inches per side. Decks are laid out to fit a standard 16:9 area and keep the page shape.
        private const double MaxWidthInches = 13.333333;
        private const double MaxHeightInches = 7.5;
        private const double MinInches = 1.0;
        private const double EmuPerInch = 914400.0;

        /// <summary>
        /// Writes <paramref name="outputPath"/> with one slide per PNG in <paramref name="pages"/>; each picture fills the
        /// slide (letterboxed when a later page has a different shape). The first page sets the slide size.
        /// </summary>
        public static void CreateFromPngPages(IReadOnlyList<string> pages, string outputPath, string? title = null)
        {
            if (pages.Count == 0) throw new InvalidOperationException("There are no pages to put on slides.");

            var sizes = pages.Select(PngSize).ToList();
            (long slideWidth, long slideHeight) = SlideSize(sizes[0].Width, sizes[0].Height);

            using Stream? templateStream = typeof(PptxWriter).Assembly.GetManifestResourceStream(TemplateResource);
            if (templateStream == null) throw new InvalidOperationException("The PowerPoint template is missing from this build.");
            using var template = new ZipArchive(templateStream, ZipArchiveMode.Read);

            using var file = new FileStream(outputPath, FileMode.Create, FileAccess.Write);
            using var output = new ZipArchive(file, ZipArchiveMode.Create);

            // Content types first: some OPC readers look for it before anything else
            var contentTypes = ReadXml(template, "[Content_Types].xml");
            AddPngContentType(contentTypes);
            for (int i = 0; i < pages.Count; i++)
            {
                contentTypes.Root!.Add(new XElement(ContentTypes + "Override",
                    new XAttribute("PartName", $"/ppt/slides/slide{i + 1}.xml"),
                    new XAttribute("ContentType", SlideContentType)));
            }
            WriteXml(output, "[Content_Types].xml", contentTypes);

            foreach (var entry in template.Entries)
            {
                if (IsRewritten(entry.FullName)) continue;
                CopyEntry(entry, output);
            }

            var presentation = ReadXml(template, "ppt/presentation.xml");
            var slideList = presentation.Root!.Element(P + "sldIdLst");
            if (slideList == null)
            {
                slideList = new XElement(P + "sldIdLst");
                var masters = presentation.Root.Element(P + "sldMasterIdLst");
                if (masters != null) masters.AddAfterSelf(slideList);
                else presentation.Root.AddFirst(slideList);
            }
            var slideSize = presentation.Root.Element(P + "sldSz");
            if (slideSize == null)
            {
                slideSize = new XElement(P + "sldSz");
                var notes = presentation.Root.Element(P + "notesSz");
                if (notes != null) notes.AddBeforeSelf(slideSize);
                else presentation.Root.Add(slideSize);
            }
            slideSize.SetAttributeValue("cx", slideWidth.ToString(CultureInfo.InvariantCulture));
            slideSize.SetAttributeValue("cy", slideHeight.ToString(CultureInfo.InvariantCulture));

            var presentationRels = ReadXml(template, "ppt/_rels/presentation.xml.rels");
            for (int i = 0; i < pages.Count; i++)
            {
                int number = i + 1;
                string relationshipId = $"rId{1000 + number}";
                slideList.Add(new XElement(P + "sldId",
                    new XAttribute("id", 256 + i),
                    new XAttribute(R + "id", relationshipId)));
                presentationRels.Root!.Add(new XElement(Relationships + "Relationship",
                    new XAttribute("Id", relationshipId),
                    new XAttribute("Type", SlideRelationship),
                    new XAttribute("Target", $"slides/slide{number}.xml")));

                long drawWidth = slideWidth, drawHeight = slideHeight;
                double scale = Math.Min((double)slideWidth / sizes[i].Width, (double)slideHeight / sizes[i].Height);
                drawWidth = Math.Max(1, (long)Math.Round(sizes[i].Width * scale));
                drawHeight = Math.Max(1, (long)Math.Round(sizes[i].Height * scale));
                long x = (slideWidth - drawWidth) / 2;
                long y = (slideHeight - drawHeight) / 2;

                WriteText(output, $"ppt/slides/slide{number}.xml", SlideXml(number, x, y, drawWidth, drawHeight));
                WriteText(output, $"ppt/slides/_rels/slide{number}.xml.rels", SlideRelsXml(number));
                CopyFileToEntry(pages[i], output, $"ppt/media/image{number}.png");
            }

            WriteXml(output, "ppt/presentation.xml", presentation);
            WriteXml(output, "ppt/_rels/presentation.xml.rels", presentationRels);

            var app = ReadXml(template, "docProps/app.xml");
            app.Root!.Element(ExtendedProperties + "Slides")?.SetValue(pages.Count);
            WriteXml(output, "docProps/app.xml", app);

            var core = ReadXml(template, "docProps/core.xml");
            if (!string.IsNullOrWhiteSpace(title)) core.Root!.Element(CoreProperties + "title")?.SetValue(title);
            string now = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            core.Root!.Element(Terms + "created")?.SetValue(now);
            core.Root.Element(Terms + "modified")?.SetValue(now);
            WriteXml(output, "docProps/core.xml", core);
        }

        private static bool IsRewritten(string part) =>
            part is "[Content_Types].xml" or "ppt/presentation.xml" or "ppt/_rels/presentation.xml.rels"
                or "docProps/app.xml" or "docProps/core.xml"
            || part.StartsWith("ppt/slides/", StringComparison.Ordinal)
            || part.StartsWith("ppt/media/", StringComparison.Ordinal);

        private static (int Width, int Height) PngSize(string path)
        {
            using var stream = File.OpenRead(path);
            Span<byte> header = stackalloc byte[24];
            stream.ReadExactly(header);
            if (header[0] != 0x89 || header[1] != (byte)'P' || header[2] != (byte)'N' || header[3] != (byte)'G'
                || header[12] != (byte)'I' || header[13] != (byte)'H' || header[14] != (byte)'D' || header[15] != (byte)'R')
            {
                throw new InvalidOperationException($"{Path.GetFileName(path)} is not a PNG picture.");
            }
            int width = BinaryPrimitives.ReadInt32BigEndian(header.Slice(16, 4));
            int height = BinaryPrimitives.ReadInt32BigEndian(header.Slice(20, 4));
            if (width <= 0 || height <= 0) throw new InvalidOperationException($"{Path.GetFileName(path)} has no pixels.");
            return (width, height);
        }

        /// <summary>A slide shape that fits a 16:9 area but keeps the page's proportions; never outside PowerPoint's limits.</summary>
        private static (long Width, long Height) SlideSize(int width, int height)
        {
            double scale = Math.Min(MaxWidthInches / width, MaxHeightInches / height);
            double inchesWide = Math.Clamp(width * scale, MinInches, MaxWidthInches);
            double inchesHigh = Math.Clamp(height * scale, MinInches, MaxHeightInches);
            return ((long)Math.Round(inchesWide * EmuPerInch), (long)Math.Round(inchesHigh * EmuPerInch));
        }

        private static string SlideXml(int number, long x, long y, long width, long height) =>
            string.Create(CultureInfo.InvariantCulture, $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <p:sld xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships" xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main">
                  <p:cSld>
                    <p:bg><p:bgPr><a:solidFill><a:srgbClr val="FFFFFF"/></a:solidFill><a:effectLst/></p:bgPr></p:bg>
                    <p:spTree>
                      <p:nvGrpSpPr><p:cNvPr id="1" name=""/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>
                      <p:grpSpPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="0" cy="0"/><a:chOff x="0" y="0"/><a:chExt cx="0" cy="0"/></a:xfrm></p:grpSpPr>
                      <p:pic>
                        <p:nvPicPr>
                          <p:cNvPr id="2" name="Page {number}"/>
                          <p:cNvPicPr><a:picLocks noChangeAspect="1"/></p:cNvPicPr>
                          <p:nvPr/>
                        </p:nvPicPr>
                        <p:blipFill>
                          <a:blip r:embed="rId1"/>
                          <a:stretch><a:fillRect/></a:stretch>
                        </p:blipFill>
                        <p:spPr>
                          <a:xfrm><a:off x="{x}" y="{y}"/><a:ext cx="{width}" cy="{height}"/></a:xfrm>
                          <a:prstGeom prst="rect"><a:avLst/></a:prstGeom>
                        </p:spPr>
                      </p:pic>
                    </p:spTree>
                  </p:cSld>
                  <p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr>
                </p:sld>
                """);

        private static string SlideRelsXml(int number) => $"""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="{ImageRelationship}" Target="../media/image{number}.png"/>
              <Relationship Id="rId2" Type="{LayoutRelationship}" Target="{BlankLayoutTarget}"/>
            </Relationships>
            """;

        private static XDocument ReadXml(ZipArchive zip, string part)
        {
            var entry = zip.GetEntry(part) ?? throw new InvalidOperationException($"The PowerPoint template is missing {part}.");
            using var stream = entry.Open();
            return XDocument.Load(stream);
        }

        private static void AddPngContentType(XDocument contentTypes)
        {
            if (contentTypes.Root!.Elements(ContentTypes + "Default")
                .Any(e => string.Equals((string?)e.Attribute("Extension"), "png", StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }
            var png = new XElement(ContentTypes + "Default",
                new XAttribute("Extension", "png"),
                new XAttribute("ContentType", "image/png"));
            var firstOverride = contentTypes.Root.Elements(ContentTypes + "Override").FirstOrDefault();
            if (firstOverride != null) firstOverride.AddBeforeSelf(png);
            else contentTypes.Root.Add(png);
        }

        private static void CopyEntry(ZipArchiveEntry source, ZipArchive output)
        {
            using var input = source.Open();
            using var target = output.CreateEntry(source.FullName, CompressionLevel.Optimal).Open();
            input.CopyTo(target);
        }

        private static void CopyFileToEntry(string path, ZipArchive output, string part)
        {
            using var input = File.OpenRead(path);
            using var target = output.CreateEntry(part, CompressionLevel.Optimal).Open();
            input.CopyTo(target);
        }

        private static void WriteXml(ZipArchive zip, string part, XDocument document)
        {
            using var stream = new MemoryStream();
            var settings = new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false };
            using (var writer = XmlWriter.Create(stream, settings)) document.Save(writer);
            WriteBytes(zip, part, stream.ToArray());
        }

        private static void WriteText(ZipArchive zip, string part, string text) =>
            WriteBytes(zip, part, new UTF8Encoding(false).GetBytes(text));

        private static void WriteBytes(ZipArchive zip, string part, byte[] bytes)
        {
            using var stream = zip.CreateEntry(part, CompressionLevel.Optimal).Open();
            stream.Write(bytes, 0, bytes.Length);
        }
    }
}
