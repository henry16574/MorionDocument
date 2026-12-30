using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Morion.Document;

/// <summary>
/// Converts between ZIP-based OPC packages and Microsoft Word Flat OPC XML (<c>&lt;pkg:package&gt;</c>) documents.
/// </summary>
public static class FlatOpcXmlConverter
{
    private const string PkgNamespaceName = "http://schemas.microsoft.com/office/2006/xmlPackage";
    private static readonly XNamespace PkgNs = PkgNamespaceName;
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly DateTime DeterministicUtc = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>Performs the is flat opc xml operation.</summary>
    public static bool IsFlatOpcXml(ReadOnlySpan<byte> data)
    {
        int offset = 0;
        if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
        {
            offset = 3;
        }

        while (offset < data.Length && data[offset] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
        {
            offset++;
        }

        if (offset >= data.Length || data[offset] != (byte)'<')
        {
            return false;
        }

        int len = Math.Min(data.Length - offset, 8192);
        string header = Encoding.UTF8.GetString(data.Slice(offset, len));
        if (!header.Contains(PkgNamespaceName, StringComparison.Ordinal))
        {
            return false;
        }

        if (header.Contains("<package", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Accept any XML namespace prefix on the root <prefix:package ...> element (e.g. <pkg:package> or <p:package>).
        ReadOnlySpan<char> headerSpan = header.AsSpan();
        int searchPos = 0;
        while (searchPos < headerSpan.Length)
        {
            int idx = headerSpan[searchPos..].IndexOf(":package", StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
            {
                break;
            }

            int absIdx = searchPos + idx;
            int afterIdx = absIdx + ":package".Length;
            bool validEnd = afterIdx >= headerSpan.Length ||
                            headerSpan[afterIdx] is ' ' or '\t' or '\r' or '\n' or '>' or '/';
            if (validEnd)
            {
                int scan = absIdx - 1;
                while (scan >= 0 && (char.IsLetterOrDigit(headerSpan[scan]) || headerSpan[scan] is '_' or '-' or '.'))
                {
                    scan--;
                }

                if (scan >= 0 && headerSpan[scan] == '<' && absIdx - scan > 1)
                {
                    return true;
                }
            }

            searchPos = afterIdx;
        }

        return false;
    }

    /// <summary>Performs the to flat opc xml operation.</summary>
    public static string ToFlatOpcXml(byte[] opcPackageBytes, OoxmlDocumentKind? kindHint = null)
    {
        ArgumentNullException.ThrowIfNull(opcPackageBytes);
        using var ms = new MemoryStream(opcPackageBytes, writable: false);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false);

        var entryMap = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string norm = OoxmlXmlSecurity.NormalizeAndValidatePartPath(entry.FullName);
            if (!string.IsNullOrEmpty(norm) && !norm.EndsWith('/'))
            {
                entryMap[norm] = entry;
            }
        }

        long totalUncompressed = 0;
        XDocument? ctDoc = null;
        if (entryMap.TryGetValue("[Content_Types].xml", out ZipArchiveEntry? ctEntry))
        {
            using Stream ctStream = ctEntry.Open();
            ctDoc = OoxmlXmlSecurity.LoadSecureXDocumentBounded(ctStream, ref totalUncompressed, "[Content_Types].xml");
        }

        if (OoxmlFormatCatalog.HasMacroParts(entryMap.Keys, ctDoc))
        {
            throw new NotSupportedException("Macro-enabled OOXML packages cannot be converted to Flat OPC XML.");
        }

        (Dictionary<string, string> defaults, Dictionary<string, string> overrides) = ParseContentTypes(ctDoc);
        var xmlParts = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase);
        var binaryParts = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        foreach (KeyValuePair<string, ZipArchiveEntry> kvp in entryMap.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (string.Equals(kvp.Key, "[Content_Types].xml", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string contentType = ResolveContentType(kvp.Key, defaults, overrides);
            using Stream es = kvp.Value.Open();
            if (IsXmlPart(kvp.Key, contentType))
            {
                xmlParts[kvp.Key] = OoxmlXmlSecurity.LoadSecureXDocumentBounded(es, ref totalUncompressed, kvp.Key);
            }
            else
            {
                binaryParts[kvp.Key] = OoxmlXmlSecurity.ReadBoundedBytes(es, ref totalUncompressed, kvp.Key);
            }
        }

        OoxmlDocumentKind kind = kindHint.HasValue && kindHint.Value != OoxmlDocumentKind.Unknown
            ? kindHint.Value
            : OoxmlPackageValidator.DetectDocumentKind(xmlParts);

        var pkgRoot = new XElement(PkgNs + "package",
            new XAttribute(XNamespace.Xmlns + "pkg", PkgNamespaceName));

        foreach (string partPath in entryMap.Keys
            .Where(k => !string.Equals(k, "[Content_Types].xml", StringComparison.OrdinalIgnoreCase))
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            string contentType = ResolveContentType(partPath, defaults, overrides);
            string pkgName = "/" + partPath;

            if (xmlParts.TryGetValue(partPath, out XDocument? partDoc) && partDoc.Root is not null)
            {
                pkgRoot.Add(new XElement(PkgNs + "part",
                    new XAttribute(PkgNs + "name", pkgName),
                    new XAttribute(PkgNs + "contentType", contentType),
                    new XElement(PkgNs + "xmlData", new XElement(partDoc.Root))));
            }
            else if (binaryParts.TryGetValue(partPath, out byte[]? bytes))
            {
                pkgRoot.Add(new XElement(PkgNs + "part",
                    new XAttribute(PkgNs + "name", pkgName),
                    new XAttribute(PkgNs + "contentType", contentType),
                    new XAttribute(PkgNs + "compression", "store"),
                    new XElement(PkgNs + "binaryData", Convert.ToBase64String(bytes))));
            }
        }

        var flatDoc = new XDocument(new XDeclaration("1.0", "utf-8", "yes"));
        if (kind == OoxmlDocumentKind.Word)
        {
            flatDoc.Add(new XProcessingInstruction("mso-application", "progid=\"Word.Document\""));
        }

        flatDoc.Add(pkgRoot);

        using var sw = new Utf8StringWriter();
        var settings = new XmlWriterSettings
        {
            Encoding = Utf8NoBom,
            Indent = false,
            OmitXmlDeclaration = false,
            CloseOutput = false
        };
        using (var writer = XmlWriter.Create(sw, settings))
        {
            flatDoc.Save(writer);
        }

        return sw.ToString();
    }

    /// <summary>Performs the save as flat opc xml operation.</summary>
    public static void SaveAsFlatOpcXml(string inputOpcPath, string outputXmlPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputOpcPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputXmlPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(inputOpcPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputXmlPath);

        byte[] opcBytes = File.ReadAllBytes(inputOpcPath);
        string flatXml = ToFlatOpcXml(opcBytes);
        string fullOut = Path.GetFullPath(outputXmlPath);
        string? dir = Path.GetDirectoryName(fullOut);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(fullOut, flatXml, Utf8NoBom);
    }

    /// <summary>Performs the from flat opc xml operation.</summary>
    public static byte[] FromFlatOpcXml(string flatOpcXml)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(flatOpcXml);
        XDocument doc = OoxmlXmlSecurity.ParseSecureXDocument(flatOpcXml);
        return BuildOpcFromFlatDoc(doc);
    }

    /// <summary>Performs the from flat opc xml operation.</summary>
    public static byte[] FromFlatOpcXml(byte[] xmlBytes)
    {
        ArgumentNullException.ThrowIfNull(xmlBytes);
        using var ms = new MemoryStream(xmlBytes, writable: false);
        return FromFlatOpcXml(ms);
    }

    /// <summary>Performs the from flat opc xml operation.</summary>
    public static byte[] FromFlatOpcXml(Stream xmlStream)
    {
        ArgumentNullException.ThrowIfNull(xmlStream);
        XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(xmlStream);
        return BuildOpcFromFlatDoc(doc);
    }

    /// <summary>Performs the save from flat opc xml operation.</summary>
    public static void SaveFromFlatOpcXml(string inputXmlPath, string outputOpcPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputXmlPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputOpcPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputOpcPath);

        byte[] xmlBytes = File.ReadAllBytes(inputXmlPath);
        byte[] opcBytes = FromFlatOpcXml(xmlBytes);
        string fullOut = Path.GetFullPath(outputOpcPath);
        string? dir = Path.GetDirectoryName(fullOut);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllBytes(fullOut, opcBytes);
    }

    internal static byte[] ReadStreamBytes(Stream stream)
    {
        if (stream is MemoryStream ms && ms.TryGetBuffer(out ArraySegment<byte> seg) && ms.Position == 0)
        {
            if (seg.Count > OoxmlXmlSecurity.DefaultMaxTotalUncompressedBytes)
            {
                throw new InvalidDataException(
                    $"Input stream exceeds maximum allowed size ({OoxmlXmlSecurity.DefaultMaxTotalUncompressedBytes} bytes).");
            }

            return seg.ToArray();
        }

        long totalRead = 0;
        return OoxmlXmlSecurity.ReadBoundedBytes(
            stream,
            ref totalRead,
            partName: "input stream",
            maxEntryBytes: OoxmlXmlSecurity.DefaultMaxTotalUncompressedBytes,
            maxTotalBytes: OoxmlXmlSecurity.DefaultMaxTotalUncompressedBytes);
    }

    internal static byte[] UnwrapIfFlatOpc(byte[] rawBytes) =>
        IsFlatOpcXml(rawBytes) ? FromFlatOpcXml(rawBytes) : rawBytes;

    private static byte[] BuildOpcFromFlatDoc(XDocument doc)
    {
        XElement? root = doc.Root;
        if (root is null || root.Name.LocalName != "package" || root.Name.NamespaceName != PkgNamespaceName)
        {
            throw new InvalidDataException("Document is not a valid Flat OPC XML (<pkg:package>) document.");
        }

        var writer = new OpcPackageWriter(DeterministicUtc);
        var defaultMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["rels"] = "application/vnd.openxmlformats-package.relationships+xml",
            ["xml"] = "application/xml"
        };

        var partNames = new List<string>();
        var parsedParts = new List<(string Path, string ContentType, XElement? XmlRoot, byte[]? BinaryBytes)>();

        foreach (XElement partEl in root.Elements().Where(e => e.Name.LocalName == "part" && e.Name.NamespaceName == PkgNamespaceName))
        {
            string? rawName = (string?)partEl.Attribute(PkgNs + "name") ?? (string?)partEl.Attribute("name");
            if (string.IsNullOrWhiteSpace(rawName))
            {
                throw new InvalidDataException("Flat OPC <pkg:part> is missing pkg:name attribute.");
            }

            string partPath = OoxmlXmlSecurity.NormalizeAndValidatePartPath(rawName);
            if (string.IsNullOrEmpty(partPath) || partPath.EndsWith('/'))
            {
                throw new InvalidDataException($"Flat OPC <pkg:part> has an invalid part path '{rawName}'.");
            }
            if (string.Equals(partPath, "[Content_Types].xml", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string contentType = (string?)partEl.Attribute(PkgNs + "contentType")
                ?? (string?)partEl.Attribute("contentType")
                ?? "application/xml";

            if (OoxmlFormatCatalog.IsMacroPartName(partPath) || OoxmlFormatCatalog.IsMacroContentType(contentType))
            {
                throw new NotSupportedException(
                    $"Macro-enabled part or content type ('{partPath}', '{contentType}') is strictly prohibited in Flat OPC XML.");
            }

            partNames.Add(partPath);
            XElement? xmlData = partEl.Elements().FirstOrDefault(e => e.Name.LocalName == "xmlData" && e.Name.NamespaceName == PkgNamespaceName);
            if (xmlData is not null)
            {
                XElement? payload = xmlData.Elements().FirstOrDefault()
                    ?? throw new InvalidDataException($"Flat OPC part '{partPath}' has empty <pkg:xmlData>.");
                parsedParts.Add((partPath, contentType, new XElement(payload), null));
                continue;
            }

            XElement? binData = partEl.Elements().FirstOrDefault(e => e.Name.LocalName == "binaryData" && e.Name.NamespaceName == PkgNamespaceName);
            if (binData is not null)
            {
                byte[] bytes = Convert.FromBase64String(binData.Value.Trim());
                parsedParts.Add((partPath, contentType, null, bytes));
                continue;
            }

            throw new InvalidDataException($"Flat OPC part '{partPath}' must contain <pkg:xmlData> or <pkg:binaryData>.");
        }

        if (OoxmlFormatCatalog.HasMacroParts(partNames))
        {
            throw new NotSupportedException("Macro-enabled parts are strictly prohibited.");
        }

        foreach ((string partPath, string contentType, XElement? xmlRoot, byte[]? binaryBytes) in parsedParts)
        {
            if (xmlRoot is not null)
            {
                var xdoc = new XDocument(new XDeclaration("1.0", "utf-8", "yes"), xmlRoot);
                bool needsOverride = !partPath.EndsWith(".rels", StringComparison.OrdinalIgnoreCase) &&
                                     (!partPath.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                                      !string.Equals(contentType, "application/xml", StringComparison.OrdinalIgnoreCase));
                writer.AddXmlPart(partPath, xdoc, needsOverride ? contentType : null);
            }
            else if (binaryBytes is not null)
            {
                string ext = Path.GetExtension(partPath).TrimStart('.').ToLowerInvariant();
                if (!string.IsNullOrEmpty(ext))
                {
                    if (!defaultMap.TryGetValue(ext, out string? existingCt))
                    {
                        defaultMap[ext] = contentType;
                        writer.AddBinaryPart(partPath, binaryBytes, ext, contentType);
                        continue;
                    }

                    if (!string.Equals(existingCt, contentType, StringComparison.OrdinalIgnoreCase))
                    {
                        writer.AddBinaryPart(partPath, binaryBytes);
                        writer.AddOverrideContentType(partPath, contentType);
                        continue;
                    }

                    writer.AddBinaryPart(partPath, binaryBytes);
                }
                else
                {
                    writer.AddBinaryPart(partPath, binaryBytes);
                    writer.AddOverrideContentType(partPath, contentType);
                }
            }
        }

        return writer.ToBytes();
    }

    private static (Dictionary<string, string> Defaults, Dictionary<string, string> Overrides) ParseContentTypes(XDocument? ctDoc)
    {
        var defaults = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["rels"] = "application/vnd.openxmlformats-package.relationships+xml",
            ["xml"] = "application/xml"
        };
        var overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (ctDoc?.Root is null)
        {
            return (defaults, overrides);
        }

        foreach (XElement el in ctDoc.Root.Elements())
        {
            if (el.Name.LocalName == "Default")
            {
                string? ext = (string?)el.Attribute("Extension");
                string? ct = (string?)el.Attribute("ContentType");
                if (!string.IsNullOrEmpty(ext) && !string.IsNullOrEmpty(ct))
                {
                    defaults[ext.TrimStart('.')] = ct;
                }
            }
            else if (el.Name.LocalName == "Override")
            {
                string? partName = (string?)el.Attribute("PartName");
                string? ct = (string?)el.Attribute("ContentType");
                if (!string.IsNullOrEmpty(partName) && !string.IsNullOrEmpty(ct))
                {
                    overrides[partName.Replace('\\', '/').TrimStart('/')] = ct;
                }
            }
        }

        return (defaults, overrides);
    }

    private static string ResolveContentType(
        string partPath,
        Dictionary<string, string> defaults,
        Dictionary<string, string> overrides)
    {
        if (overrides.TryGetValue(partPath, out string? ov))
        {
            return ov;
        }

        string ext = Path.GetExtension(partPath).TrimStart('.');
        if (!string.IsNullOrEmpty(ext) && defaults.TryGetValue(ext, out string? def))
        {
            return def;
        }

        return partPath.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
            ? "application/xml"
            : "application/octet-stream";
    }

    private static bool IsXmlPart(string partPath, string contentType) =>
        partPath.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
        partPath.EndsWith(".rels", StringComparison.OrdinalIgnoreCase) ||
        contentType.EndsWith("+xml", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(contentType, "application/xml", StringComparison.OrdinalIgnoreCase);

    private sealed class Utf8StringWriter : StringWriter
    {
        public override Encoding Encoding => Utf8NoBom;
    }
}
