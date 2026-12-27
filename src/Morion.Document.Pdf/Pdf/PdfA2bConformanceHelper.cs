using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Morion.Document.Pdf;

/// <summary>
/// Emits PDF/A-2b archival conformance artifacts: XMP <c>/Metadata</c> declaring
/// <c>pdfaid:part=2</c> and <c>pdfaid:conformance=B</c>, plus a valid compact sRGB ICC v2.1
/// profile and <c>/OutputIntents</c> dictionary.
/// </summary>
internal static class PdfA2bConformanceHelper
{
    public static byte[] BuildPdfA2bXmpMetadataStreamObject(
        DocumentMetadata meta,
        PdfAConformanceLevel level = PdfAConformanceLevel.PdfA2b,
        bool pdfUaEnabled = false,
        PdfFacturXMetadata? facturX = null,
        PdfUaConformanceLevel pdfUaLevel = PdfUaConformanceLevel.None)
    {
        static string Esc(string? s) => string.IsNullOrEmpty(s)
            ? string.Empty
            : s.Replace("&", "&amp;", StringComparison.Ordinal)
               .Replace("<", "&lt;", StringComparison.Ordinal)
               .Replace(">", "&gt;", StringComparison.Ordinal);

        PdfUaConformanceLevel effectiveUa = pdfUaLevel != PdfUaConformanceLevel.None
            ? pdfUaLevel
            : (pdfUaEnabled ? PdfUaConformanceLevel.PdfUa1 : PdfUaConformanceLevel.None);

        string pdfaNs = level != PdfAConformanceLevel.None
            ? " xmlns:pdfaid=\"http://www.aiim.org/pdfa/ns/id/\""
            : string.Empty;

        string pdfaBody = level switch
        {
            PdfAConformanceLevel.None => string.Empty,
            PdfAConformanceLevel.PdfA1b => "<pdfaid:part>1</pdfaid:part><pdfaid:conformance>B</pdfaid:conformance>",
            PdfAConformanceLevel.PdfA1a => "<pdfaid:part>1</pdfaid:part><pdfaid:conformance>A</pdfaid:conformance>",
            PdfAConformanceLevel.PdfA2b => "<pdfaid:part>2</pdfaid:part><pdfaid:conformance>B</pdfaid:conformance>",
            PdfAConformanceLevel.PdfA2u => "<pdfaid:part>2</pdfaid:part><pdfaid:conformance>U</pdfaid:conformance>",
            PdfAConformanceLevel.PdfA2a => "<pdfaid:part>2</pdfaid:part><pdfaid:conformance>A</pdfaid:conformance>",
            PdfAConformanceLevel.PdfA3b => "<pdfaid:part>3</pdfaid:part><pdfaid:conformance>B</pdfaid:conformance>",
            PdfAConformanceLevel.PdfA3u => "<pdfaid:part>3</pdfaid:part><pdfaid:conformance>U</pdfaid:conformance>",
            PdfAConformanceLevel.PdfA3a => "<pdfaid:part>3</pdfaid:part><pdfaid:conformance>A</pdfaid:conformance>",
            PdfAConformanceLevel.PdfA4 => "<pdfaid:part>4</pdfaid:part><pdfaid:rev>2020</pdfaid:rev>",
            PdfAConformanceLevel.PdfA4f => "<pdfaid:part>4</pdfaid:part><pdfaid:rev>2020</pdfaid:rev><pdfaid:conformance>F</pdfaid:conformance>",
            PdfAConformanceLevel.PdfA4e => "<pdfaid:part>4</pdfaid:part><pdfaid:rev>2020</pdfaid:rev><pdfaid:conformance>E</pdfaid:conformance>",
            _ => "<pdfaid:part>2</pdfaid:part><pdfaid:conformance>B</pdfaid:conformance>"
        };

        string uaNs = effectiveUa != PdfUaConformanceLevel.None
            ? " xmlns:pdfuaid=\"http://www.aiim.org/pdfua/ns/id/\""
            : string.Empty;
        string uaBody = effectiveUa switch
        {
            PdfUaConformanceLevel.PdfUa1 => "<pdfuaid:part>1</pdfuaid:part>",
            PdfUaConformanceLevel.PdfUa2 => "<pdfuaid:part>2</pdfuaid:part><pdfuaid:rev>2024</pdfuaid:rev>",
            _ => string.Empty
        };

        bool needsPdfUaExtensionSchema = effectiveUa != PdfUaConformanceLevel.None &&
            level is PdfAConformanceLevel.PdfA1b or PdfAConformanceLevel.PdfA1a
                  or PdfAConformanceLevel.PdfA2b or PdfAConformanceLevel.PdfA2u or PdfAConformanceLevel.PdfA2a
                  or PdfAConformanceLevel.PdfA3b or PdfAConformanceLevel.PdfA3u or PdfAConformanceLevel.PdfA3a;

        string extAndFxBlock = BuildExtensionSchemasAndFacturXBlock(needsPdfUaExtensionSchema, effectiveUa, facturX, Esc);

        string xmp =
            "<?xpacket begin=\"\uFEFF\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>\n" +
            "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\">" +
            "<rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">" +
            "<rdf:Description rdf:about=\"\"" +
            " xmlns:dc=\"http://purl.org/dc/elements/1.1/\"" +
            " xmlns:pdf=\"http://ns.adobe.com/pdf/1.3/\"" +
            " xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\"" +
            pdfaNs + uaNs + ">" +
            pdfaBody + uaBody +
            $"<dc:title><rdf:Alt><rdf:li xml:lang=\"x-default\">{Esc(meta.TitleValue)}</rdf:li></rdf:Alt></dc:title>" +
            $"<dc:creator><rdf:Seq><rdf:li>{Esc(meta.AuthorValue)}</rdf:li></rdf:Seq></dc:creator>" +
            $"<dc:description><rdf:Alt><rdf:li xml:lang=\"x-default\">{Esc(meta.SubjectValue)}</rdf:li></rdf:Alt></dc:description>" +
            $"<pdf:Keywords>{Esc(meta.KeywordsValue)}</pdf:Keywords>" +
            "<pdf:Producer>Morion.Document 1.15.0</pdf:Producer>" +
            "<xmp:CreatorTool>Morion.Document</xmp:CreatorTool>" +
            "<xmp:CreateDate>2026-01-01T00:00:00Z</xmp:CreateDate>" +
            "<xmp:ModifyDate>2026-01-01T00:00:00Z</xmp:ModifyDate>" +
            "</rdf:Description>" +
            extAndFxBlock +
            "</rdf:RDF>" +
            "</x:xmpmeta>\n" +
            "<?xpacket end=\"w\"?>";

        byte[] xmpBytes = Encoding.UTF8.GetBytes(xmp);
        return PdfWriterEngine.BuildStreamObject(
            string.Create(CultureInfo.InvariantCulture, $"<< /Type /Metadata /Subtype /XML /Length {xmpBytes.Length} >>"),
            xmpBytes);
    }

    private static string BuildExtensionSchemasAndFacturXBlock(
        bool includePdfUaSchema,
        PdfUaConformanceLevel uaLevel,
        PdfFacturXMetadata? fx,
        Func<string?, string> esc)
    {
        if (!includePdfUaSchema && fx is null)
            return string.Empty;

        var bagItems = new StringBuilder();
        if (includePdfUaSchema)
        {
            string revProp = uaLevel == PdfUaConformanceLevel.PdfUa2
                ? "<rdf:li rdf:parseType=\"Resource\"><pdfaProperty:name>rev</pdfaProperty:name><pdfaProperty:valueType>Integer</pdfaProperty:valueType><pdfaProperty:category>internal</pdfaProperty:category><pdfaProperty:description>Four-digit year of the date of publication or revision</pdfaProperty:description></rdf:li>"
                : string.Empty;
            bagItems.Append(
                "<rdf:li rdf:parseType=\"Resource\">" +
                "<pdfaSchema:schema>PDF/UA Universal Accessibility Schema</pdfaSchema:schema>" +
                "<pdfaSchema:namespaceURI>http://www.aiim.org/pdfua/ns/id/</pdfaSchema:namespaceURI>" +
                "<pdfaSchema:prefix>pdfuaid</pdfaSchema:prefix>" +
                "<pdfaSchema:property><rdf:Seq>" +
                "<rdf:li rdf:parseType=\"Resource\"><pdfaProperty:name>part</pdfaProperty:name><pdfaProperty:valueType>Integer</pdfaProperty:valueType><pdfaProperty:category>internal</pdfaProperty:category><pdfaProperty:description>Part of ISO 14289 standard</pdfaProperty:description></rdf:li>" +
                revProp +
                "</rdf:Seq></pdfaSchema:property></rdf:li>");
        }

        string fxProps = string.Empty;
        string fxNs = string.Empty;
        if (fx is not null)
        {
            string profileStr = fx.Profile switch
            {
                PdfFacturXProfile.Minimum => "MINIMUM",
                PdfFacturXProfile.BasicWl => "BASIC WL",
                PdfFacturXProfile.Basic => "BASIC",
                PdfFacturXProfile.Extended => "EXTENDED",
                _ => "EN 16931"
            };
            fxNs = " xmlns:fx=\"urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#\"";
            bagItems.Append(
                "<rdf:li rdf:parseType=\"Resource\">" +
                "<pdfaSchema:schema>Factur-X PDFA Extension Schema</pdfaSchema:schema>" +
                "<pdfaSchema:namespaceURI>urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#</pdfaSchema:namespaceURI>" +
                "<pdfaSchema:prefix>fx</pdfaSchema:prefix>" +
                "<pdfaSchema:property><rdf:Seq>" +
                "<rdf:li rdf:parseType=\"Resource\"><pdfaProperty:name>DocumentFileName</pdfaProperty:name><pdfaProperty:valueType>Text</pdfaProperty:valueType><pdfaProperty:category>external</pdfaProperty:category><pdfaProperty:description>name of the embedded XML invoice file</pdfaProperty:description></rdf:li>" +
                "<rdf:li rdf:parseType=\"Resource\"><pdfaProperty:name>DocumentType</pdfaProperty:name><pdfaProperty:valueType>Text</pdfaProperty:valueType><pdfaProperty:category>external</pdfaProperty:category><pdfaProperty:description>INVOICE</pdfaProperty:description></rdf:li>" +
                "<rdf:li rdf:parseType=\"Resource\"><pdfaProperty:name>Version</pdfaProperty:name><pdfaProperty:valueType>Text</pdfaProperty:valueType><pdfaProperty:category>external</pdfaProperty:category><pdfaProperty:description>Factur-X version</pdfaProperty:description></rdf:li>" +
                "<rdf:li rdf:parseType=\"Resource\"><pdfaProperty:name>ConformanceLevel</pdfaProperty:name><pdfaProperty:valueType>Text</pdfaProperty:valueType><pdfaProperty:category>external</pdfaProperty:category><pdfaProperty:description>Factur-X conformance profile</pdfaProperty:description></rdf:li>" +
                "</rdf:Seq></pdfaSchema:property></rdf:li>");
            fxProps =
                $"<fx:DocumentType>{esc(fx.DocumentType)}</fx:DocumentType>" +
                $"<fx:DocumentFileName>{esc(fx.FileName)}</fx:DocumentFileName>" +
                $"<fx:Version>{esc(fx.Version)}</fx:Version>" +
                $"<fx:ConformanceLevel>{profileStr}</fx:ConformanceLevel>";
        }

        return
            "<rdf:Description rdf:about=\"\"" +
            " xmlns:pdfaExtension=\"http://www.aiim.org/pdfa/ns/extension/\"" +
            " xmlns:pdfaSchema=\"http://www.aiim.org/pdfa/ns/schema#\"" +
            " xmlns:pdfaProperty=\"http://www.aiim.org/pdfa/ns/property#\"" +
            fxNs + ">" +
            "<pdfaExtension:schemas><rdf:Bag>" +
            bagItems +
            "</rdf:Bag></pdfaExtension:schemas>" +
            fxProps +
            "</rdf:Description>";
    }

    public static int EmitSrgbOutputIntent(SortedDictionary<int, byte[]> objects, ref int nextId)
    {
        byte[] iccProfile = BuildCompactSrgbIccProfile();
        byte[] iccCompressed = PdfWriterEngine.CompressZlib(iccProfile);

        int iccObjId = nextId++;
        objects[iccObjId] = PdfWriterEngine.BuildStreamObject(
            string.Create(CultureInfo.InvariantCulture,
                $"<< /N 3 /Alternate /DeviceRGB /Filter /FlateDecode /Length {iccCompressed.Length} >>"),
            iccCompressed);

        int intentObjId = nextId++;
        objects[intentObjId] = PdfWriterEngine.AsciiBytes(
            string.Create(CultureInfo.InvariantCulture,
                $"<< /Type /OutputIntent /S /GTS_PDFA1 /OutputConditionIdentifier (sRGB IEC61966-2.1) /RegistryName (http://www.color.org) /Info (sRGB IEC61966-2.1) /DestOutputProfile {iccObjId} 0 R >>"));

        return intentObjId;
    }

    /// <summary>
    /// Builds a deterministic, spec-valid ICC v2.1 sRGB monitor profile (<c>acsp</c>) containing
    /// the mandatory RGB display tags (<c>desc</c>, <c>cprt</c>, <c>wtpt</c>, <c>chad</c>, <c>rXYZ</c>, <c>gXYZ</c>, <c>bXYZ</c>,
    /// and a 1024-entry piecewise IEC 61966-2-1 sRGB TRC table for <c>rTRC</c>, <c>gTRC</c>, <c>bTRC</c>).
    /// </summary>
    internal static byte[] BuildCompactSrgbIccProfile()
    {
        byte[] descTag = BuildTextDescriptionTag("sRGB IEC61966-2.1");
        byte[] cprtTag = BuildTextTag("Morion.Document sRGB");
        byte[] wtptTag = BuildXyzTag(0.950455, 1.000000, 1.089050);
        // Bradford chromatic adaptation matrix (D65 -> D50 PCS) per ICC v2/v4 sRGB specification
        byte[] chadTag = BuildS15Fixed16ArrayTag(
            [1.047886, 0.022919, -0.050217, 0.029587, 0.990479, -0.017075, -0.009247, 0.015076, 0.751678]);
        byte[] rXyzTag = BuildXyzTag(0.436066, 0.222488, 0.013916);
        byte[] gXyzTag = BuildXyzTag(0.385147, 0.716873, 0.097076);
        byte[] bXyzTag = BuildXyzTag(0.143066, 0.060608, 0.714096);
        byte[] trcTag = BuildSrgbPiecewiseTrcCurveTag(1024);

        // 10 tags (rTRC/gTRC/bTRC share the same 1024-point IEC 61966-2-1 curve payload offset per ICC v2.1 spec)
        (string Sig, byte[] Data, int SharedWith)[] tagDefs =
        [
            ("desc", descTag, -1),
            ("cprt", cprtTag, -1),
            ("wtpt", wtptTag, -1),
            ("chad", chadTag, -1),
            ("rXYZ", rXyzTag, -1),
            ("gXYZ", gXyzTag, -1),
            ("bXYZ", bXyzTag, -1),
            ("rTRC", trcTag, -1),
            ("gTRC", trcTag, 7),
            ("bTRC", trcTag, 7)
        ];

        const int headerSize = 128;
        int tagTableSize = 4 + tagDefs.Length * 12;
        int curOffset = Align4(headerSize + tagTableSize);

        var offsets = new int[tagDefs.Length];
        for (int i = 0; i < tagDefs.Length; i++)
        {
            if (tagDefs[i].SharedWith >= 0)
            {
                offsets[i] = offsets[tagDefs[i].SharedWith];
            }
            else
            {
                offsets[i] = curOffset;
                curOffset = Align4(curOffset + tagDefs[i].Data.Length);
            }
        }

        byte[] icc = new byte[curOffset];

        // 128-byte ICC v2.1 header
        BinaryPrimitives.WriteUInt32BigEndian(icc.AsSpan(0, 4), (uint)icc.Length);
        WriteTag4(icc, 4, "ADBE");
        BinaryPrimitives.WriteUInt32BigEndian(icc.AsSpan(8, 4), 0x02100000u); // v2.1.0
        WriteTag4(icc, 12, "mntr");
        WriteTag4(icc, 16, "RGB ");
        WriteTag4(icc, 20, "XYZ ");
        BinaryPrimitives.WriteUInt16BigEndian(icc.AsSpan(24, 2), 2026);
        BinaryPrimitives.WriteUInt16BigEndian(icc.AsSpan(26, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(icc.AsSpan(28, 2), 1);
        WriteTag4(icc, 36, "acsp");
        WriteTag4(icc, 40, "MSFT");
        // PCS D50 illuminant (s15Fixed16)
        BinaryPrimitives.WriteInt32BigEndian(icc.AsSpan(68, 4), ToS15Fixed16(0.9642));
        BinaryPrimitives.WriteInt32BigEndian(icc.AsSpan(72, 4), ToS15Fixed16(1.0000));
        BinaryPrimitives.WriteInt32BigEndian(icc.AsSpan(76, 4), ToS15Fixed16(0.8249));

        // Tag table
        BinaryPrimitives.WriteUInt32BigEndian(icc.AsSpan(headerSize, 4), (uint)tagDefs.Length);
        for (int i = 0; i < tagDefs.Length; i++)
        {
            int entryPos = headerSize + 4 + i * 12;
            WriteTag4(icc, entryPos, tagDefs[i].Sig);
            BinaryPrimitives.WriteUInt32BigEndian(icc.AsSpan(entryPos + 4, 4), (uint)offsets[i]);
            BinaryPrimitives.WriteUInt32BigEndian(icc.AsSpan(entryPos + 8, 4), (uint)tagDefs[i].Data.Length);

            if (tagDefs[i].SharedWith < 0)
                tagDefs[i].Data.CopyTo(icc.AsSpan(offsets[i]));
        }

        return icc;
    }

    private static byte[] BuildTextDescriptionTag(string ascii)
    {
        byte[] str = Encoding.ASCII.GetBytes(ascii);
        // 'desc' (4) + reserved (4) + asciiLen incl NUL (4) + ascii + NUL + unicode/script placeholders (78 bytes)
        int len = 12 + str.Length + 1 + 78;
        byte[] buf = new byte[len];
        WriteTag4(buf, 0, "desc");
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(8, 4), (uint)(str.Length + 1));
        str.CopyTo(buf.AsSpan(12));
        return buf;
    }

    private static byte[] BuildTextTag(string ascii)
    {
        byte[] str = Encoding.ASCII.GetBytes(ascii);
        byte[] buf = new byte[8 + str.Length + 1];
        WriteTag4(buf, 0, "text");
        str.CopyTo(buf.AsSpan(8));
        return buf;
    }

    private static byte[] BuildXyzTag(double x, double y, double z)
    {
        byte[] buf = new byte[20];
        WriteTag4(buf, 0, "XYZ ");
        BinaryPrimitives.WriteInt32BigEndian(buf.AsSpan(8, 4), ToS15Fixed16(x));
        BinaryPrimitives.WriteInt32BigEndian(buf.AsSpan(12, 4), ToS15Fixed16(y));
        BinaryPrimitives.WriteInt32BigEndian(buf.AsSpan(16, 4), ToS15Fixed16(z));
        return buf;
    }

    private static byte[] BuildS15Fixed16ArrayTag(double[] values)
    {
        byte[] buf = new byte[8 + values.Length * 4];
        WriteTag4(buf, 0, "sf32");
        for (int i = 0; i < values.Length; i++)
            BinaryPrimitives.WriteInt32BigEndian(buf.AsSpan(8 + i * 4, 4), ToS15Fixed16(values[i]));
        return buf;
    }

    private static byte[] BuildSrgbPiecewiseTrcCurveTag(int pointCount)
    {
        byte[] buf = new byte[12 + pointCount * 2];
        WriteTag4(buf, 0, "curv");
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(8, 4), (uint)pointCount);
        double denom = Math.Max(1, pointCount - 1);
        for (int i = 0; i < pointCount; i++)
        {
            double u = i / denom;
            double lin = u <= 0.04045 ? (u / 12.92) : Math.Pow((u + 0.055) / 1.055, 2.4);
            ushort encoded = (ushort)Math.Clamp((int)Math.Round(lin * 65535.0), 0, 65535);
            BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(12 + i * 2, 2), encoded);
        }
        return buf;
    }

    private static int ToS15Fixed16(double value) => (int)Math.Round(value * 65536.0);
    private static int Align4(int n) => (n + 3) & ~3;

    private static void WriteTag4(byte[] buffer, int offset, string fourCc)
    {
        buffer[offset] = (byte)fourCc[0];
        buffer[offset + 1] = (byte)fourCc[1];
        buffer[offset + 2] = (byte)fourCc[2];
        buffer[offset + 3] = (byte)fourCc[3];
    }
}
