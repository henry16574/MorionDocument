using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Pdf.Layout;

namespace Morion.Document.Pdf.Xfa;

/// <summary>
/// XXE 安全防護（停用 DTD/外部實體解析）之 Adobe XFA 檢視、資料填充（<c>datasets</c> 增量/無損重寫）
/// 與平面化轉換為靜態可搜尋 PDF 處理器。
/// </summary>
internal static class PdfXfaProcessor
{
    public static PdfXfaDocumentInfo Inspect(byte[] pdfBytes)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);

        if (!TryLocateXfaEntry(doc, out PdfObject? rawXfa))
            return new PdfXfaDocumentInfo(false, PdfXfaFormType.None, [], []);

        var packets = new List<(string Name, int ObjNum, XDocument Doc)>();
        LoadXfaPackets(doc, rawXfa!, packets);

        var packetInfos = new List<PdfXfaPacketInfo>(packets.Count);
        XDocument? templateDoc = null;
        XDocument? datasetsDoc = null;

        foreach ((string name, _, XDocument xDoc) in packets)
        {
            packetInfos.Add(new PdfXfaPacketInfo(name, xDoc.ToString(SaveOptions.DisableFormatting)));
            if (templateDoc is null && string.Equals(name, "template", StringComparison.OrdinalIgnoreCase))
                templateDoc = xDoc;
            if (datasetsDoc is null && string.Equals(name, "datasets", StringComparison.OrdinalIgnoreCase))
                datasetsDoc = xDoc;
        }

        if (templateDoc is null && datasetsDoc is null && packets.Count == 1)
        {
            XDocument single = packets[0].Doc;
            templateDoc = FindPacketSubtree(single, "template");
            datasetsDoc = FindPacketSubtree(single, "datasets");
        }

        PdfXfaFormType formType = DetectFormType(doc, templateDoc);
        var datasetValuesByPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var datasetValuesByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (datasetsDoc is not null)
            CollectDatasetValues(datasetsDoc, datasetValuesByPath, datasetValuesByName);

        var fields = new List<PdfXfaFieldInfo>();
        if (templateDoc is not null)
            CollectTemplateFields(templateDoc, datasetValuesByPath, datasetValuesByName, fields);

        if (fields.Count == 0 && datasetValuesByPath.Count > 0)
        {
            foreach (KeyValuePair<string, string> kvp in datasetValuesByPath)
            {
                int dot = kvp.Key.LastIndexOf('.');
                string shortName = dot >= 0 ? kvp.Key[(dot + 1)..] : kvp.Key;
                fields.Add(new PdfXfaFieldInfo(shortName, kvp.Key, kvp.Value, "textEdit", null, null, null, null));
            }
        }

        return new PdfXfaDocumentInfo(true, formType, packetInfos, fields);
    }

    public static byte[] FillDatasets(byte[] pdfBytes, IReadOnlyDictionary<string, string> fieldValues)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        ArgumentNullException.ThrowIfNull(fieldValues);

        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);
        if (!TryLocateXfaEntry(doc, out PdfObject? rawXfa))
            throw new InvalidOperationException("The PDF does not contain an AcroForm /XFA entry.");

        int targetObjNum;
        XDocument docToWrite;

        if (doc.ResolveArray(rawXfa!) is not null)
        {
            var packets = new List<(string Name, int ObjNum, XDocument Doc)>();
            LoadXfaPackets(doc, rawXfa!, packets);
            int targetIdx = packets.FindIndex(p => string.Equals(p.Name, "datasets", StringComparison.OrdinalIgnoreCase));
            if (targetIdx < 0 && packets.Count == 1)
                targetIdx = 0;
            if (targetIdx < 0 || packets[targetIdx].ObjNum <= 0)
                throw new InvalidOperationException("No writable XFA datasets packet stream was found in the PDF.");

            targetObjNum = packets[targetIdx].ObjNum;
            docToWrite = packets[targetIdx].Doc;
            ApplyValuesToDatasetsXml(docToWrite, fieldValues);
        }
        else if (rawXfa is PdfIndirectRef singleRef && doc.ResolveStream(rawXfa) is { } singleStream)
        {
            targetObjNum = singleRef.ObjectNumber;
            byte[] xmlBytes = doc.GetStreamBytes(singleStream);
            using var ms = new MemoryStream(xmlBytes, writable: false);
            docToWrite = OoxmlXmlSecurity.LoadSecureXDocument(ms);
            ApplyValuesToDatasetsXml(docToWrite, fieldValues);
        }
        else
        {
            throw new InvalidOperationException("No writable XFA datasets packet stream was found in the PDF.");
        }

        byte[] updatedXml = Encoding.UTF8.GetBytes(docToWrite.ToString(SaveOptions.DisableFormatting));
        byte[] compressed = PdfWriterEngine.CompressZlib(updatedXml);
        byte[] newObjBytes = PdfWriterEngine.BuildStreamObject(
            string.Create(CultureInfo.InvariantCulture, $"<< /Filter /FlateDecode /Length {compressed.Length} >>"),
            compressed);

        bool canUseIncremental = !doc.IsEncrypted && doc.HasValidXref && doc.LastXrefOffset > 0;
        if (canUseIncremental)
        {
            var updates = new SortedDictionary<int, byte[]> { [targetObjNum] = newObjBytes };
            int nextId = Math.Max(doc.MaxObjectId + 1, Math.Max(doc.Trailer.GetInt("Size") ?? 0, targetObjNum + 1));
            return PdfOverlaySupport.AppendIncrementalSection(doc, updates, nextId);
        }

        SortedDictionary<int, byte[]> objects = PdfOverlaySupport.CloneAllNonMetaObjects(doc, out int rewriteNextId);
        objects[targetObjNum] = newObjBytes;
        return PdfOverlaySupport.FinalizeFullRewrite(doc, objects, ref rewriteNextId, preserveClassicXref: false);
    }

    public static byte[] FlattenToStaticPdf(byte[] pdfBytes, PdfXfaFlattenOptions? options = null)
    {
        PdfXfaDocumentInfo info = Inspect(pdfBytes);
        if (!info.HasXfa)
            throw new InvalidOperationException("The PDF does not contain an AcroForm /XFA entry.");

        PdfXfaFlattenOptions opts = options ?? new PdfXfaFlattenOptions();
        PdfPageSize pageSize = opts.PageSize ?? PdfPageSize.A4;
        PdfMargins margins = opts.Margins ?? new PdfMargins();

        // Check if static XFA has explicit page coordinates and genuine static PDF page backgrounds to preserve.
        List<int> fieldPageIndices = ExtractTemplateFieldPageIndices(pdfBytes, info.Fields.Count);
        bool hasExplicitCoords = info.Fields.Any(f =>
            (f.XPt.HasValue && Math.Abs(f.XPt.Value) > 0.01) ||
            (f.YPt.HasValue && Math.Abs(f.YPt.Value) > 0.01));

        if (info.FormType == PdfXfaFormType.Static && hasExplicitCoords &&
            TryFlattenOverStaticBackground(pdfBytes, info.Fields, fieldPageIndices, opts, out byte[]? overlaidPdf))
        {
            return overlaidPdf!;
        }

        PdfDocumentBuilder builder = new PdfDocumentBuilder()
            .WithPageSize(pageSize)
            .WithMetadata(m => m.Title(opts.DocumentTitle ?? "Flattened XFA Form"));

        if (opts.Margins is { } m)
            builder.WithMargins(m.TopPt, m.RightPt, m.BottomPt, m.LeftPt);

        if (hasExplicitCoords)
        {
            var pages = PaginatePositionedFields(info.Fields, fieldPageIndices, pageSize, margins, opts);
            for (int pageIdx = 0; pageIdx < pages.Count; pageIdx++)
            {
                List<(PdfXfaFieldInfo Field, double X, double Y, double W, double H)> pageFields = pages[pageIdx];
                bool showTitle = pageIdx == 0 && !string.IsNullOrWhiteSpace(opts.DocumentTitle);
                builder.AddPage(pageSize, page =>
                {
                    if (showTitle)
                    {
                        page.AddPositionedText(
                            margins.LeftPt,
                            Math.Max(12.0, margins.TopPt * 0.4),
                            Math.Max(120.0, pageSize.WidthPt - margins.LeftPt - margins.RightPt),
                            24.0,
                            opts.DocumentTitle!,
                            Math.Max(12.0, opts.FontSizePt + 4.0),
                            bold: true,
                            colorHex: "#0F172A");
                    }

                    foreach ((PdfXfaFieldInfo field, double x, double y, double w, double h) in pageFields)
                    {
                        if (opts.IncludeFieldLabels)
                        {
                            double labelH = Math.Max(12.0, opts.FontSizePt * 1.25);
                            double labelY = Math.Max(4.0, y - labelH - 2.0);
                            page.AddPositionedText(
                                x,
                                labelY,
                                Math.Max(w, 80.0),
                                labelH,
                                field.Name,
                                Math.Max(7.0, opts.FontSizePt - 1.0),
                                bold: true,
                                colorHex: "#334155");
                        }

                        page.AddPositionedText(
                            x,
                            y,
                            w,
                            h,
                            field.Value ?? string.Empty,
                            opts.FontSizePt,
                            bold: false,
                            colorHex: "#0F172A",
                            alignment: TextAlignment.Left,
                            verticalAlignment: VerticalAlignment.Middle,
                            fillHex: "#FFFFFF",
                            borderHex: "#94A3B8");
                    }
                });
            }

            return builder.ToBytes();
        }

        builder.Compose(root =>
        {
            root.Column(col =>
            {
                col.Spacing(4.0);
                if (!string.IsNullOrWhiteSpace(opts.DocumentTitle))
                {
                    col.Item().Padding(0, 0, 6.0, 0)
                        .Text(t => t.Span(opts.DocumentTitle!).FontSize(Math.Max(12.0, opts.FontSizePt + 4.0)).Bold());
                }

                if (info.Fields.Count == 0)
                {
                    col.Item().Text(t => t.Span("(No XFA form fields)").FontSize(opts.FontSizePt));
                    return;
                }

                foreach (PdfXfaFieldInfo field in info.Fields)
                {
                    if (opts.IncludeFieldLabels)
                    {
                        col.Item().Padding(3.0, 0).Row(row =>
                        {
                            row.Spacing(8.0);
                            row.RelativeItem(1.2).Text(t => t.Span(field.Name).FontSize(opts.FontSizePt).Bold());
                            row.RelativeItem(2.0).Border(0.6, "#94A3B8").Padding(2.0, 4.0).Text(t => t.Span(field.Value ?? string.Empty).FontSize(opts.FontSizePt));
                        });
                    }
                    else
                    {
                        col.Item().Border(0.6, "#94A3B8").Padding(2.0, 4.0).Text(t => t.Span(field.Value ?? string.Empty).FontSize(opts.FontSizePt));
                    }
                }
            });
        });

        return builder.ToBytes();
    }

    private static bool TryLocateXfaEntry(PdfReaderDocument doc, out PdfObject? rawXfa)
    {
        rawXfa = null;
        if (doc.Catalog is null || !doc.Catalog.TryGet("AcroForm", out PdfObject? rawAcro))
            return false;

        PdfDict? acroDict = doc.ResolveDict(rawAcro);
        if (acroDict is null || !acroDict.TryGet("XFA", out PdfObject? candidate))
            return false;

        rawXfa = candidate;
        return candidate is not null and not PdfNull;
    }

    private static void LoadXfaPackets(
        PdfReaderDocument doc,
        PdfObject rawXfa,
        List<(string Name, int ObjNum, XDocument Doc)> packets)
    {
        if (doc.ResolveArray(rawXfa) is { } arr)
        {
            for (int i = 0; i + 1 < arr.Items.Count; i += 2)
            {
                string packetName = doc.Resolve(arr.Items[i]) is PdfString ps
                    ? ps.ToDecodedText()
                    : string.Create(CultureInfo.InvariantCulture, $"packet{i / 2}");
                int objNum = arr.Items[i + 1] is PdfIndirectRef iref ? iref.ObjectNumber : -1;
                PdfStream? stream = doc.ResolveStream(arr.Items[i + 1]);
                if (stream is null) continue;

                byte[] xmlBytes = doc.GetStreamBytes(stream);
                using var ms = new MemoryStream(xmlBytes, writable: false);
                XDocument xDoc = OoxmlXmlSecurity.LoadSecureXDocument(ms);
                packets.Add((packetName, objNum, xDoc));
            }
            return;
        }

        int singleObjNum = rawXfa is PdfIndirectRef singleRef ? singleRef.ObjectNumber : -1;
        PdfStream? singleStream = doc.ResolveStream(rawXfa);
        if (singleStream is null)
            return;

        byte[] singleXml = doc.GetStreamBytes(singleStream);
        using var singleMs = new MemoryStream(singleXml, writable: false);
        XDocument wholeDoc = OoxmlXmlSecurity.LoadSecureXDocument(singleMs);
        if (wholeDoc.Root is { } root && string.Equals(root.Name.LocalName, "xdp", StringComparison.OrdinalIgnoreCase))
        {
            bool anyChild = false;
            foreach (XElement child in root.Elements())
            {
                anyChild = true;
                packets.Add((child.Name.LocalName, singleObjNum, new XDocument(new XElement(child))));
            }
            if (!anyChild)
                packets.Add(("xdp", singleObjNum, wholeDoc));
        }
        else
        {
            packets.Add((wholeDoc.Root?.Name.LocalName ?? "xfa", singleObjNum, wholeDoc));
        }
    }

    private static XDocument? FindPacketSubtree(XDocument doc, string localName)
    {
        XElement? el = doc.Descendants().FirstOrDefault(e => string.Equals(e.Name.LocalName, localName, StringComparison.OrdinalIgnoreCase));
        return el is not null ? new XDocument(new XElement(el)) : null;
    }

    private static PdfXfaFormType DetectFormType(PdfReaderDocument doc, XDocument? templateDoc)
    {
        if (doc.Catalog is not null &&
            doc.Catalog.TryGet("NeedsRendering", out PdfObject? rawNr) &&
            doc.Resolve(rawNr) is PdfBool { Value: true })
        {
            return PdfXfaFormType.Dynamic;
        }

        if (templateDoc is not null)
        {
            foreach (XElement el in templateDoc.Descendants())
            {
                string local = el.Name.LocalName;
                if (string.Equals(local, "subform", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals((string?)el.Attribute("layout"), "tb", StringComparison.OrdinalIgnoreCase))
                {
                    return PdfXfaFormType.Dynamic;
                }
                if (string.Equals(local, "occur", StringComparison.OrdinalIgnoreCase))
                {
                    string? maxAttr = (string?)el.Attribute("max");
                    if (string.Equals(maxAttr, "-1", StringComparison.Ordinal) ||
                        (int.TryParse(maxAttr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int maxVal) && maxVal > 1))
                    {
                        return PdfXfaFormType.Dynamic;
                    }
                }
            }
        }

        return PdfXfaFormType.Static;
    }

    private static void CollectDatasetValues(
        XDocument datasetsDoc,
        Dictionary<string, string> byPath,
        Dictionary<string, string> byName)
    {
        XElement? dataRoot = datasetsDoc.Descendants()
            .FirstOrDefault(e => string.Equals(e.Name.LocalName, "data", StringComparison.OrdinalIgnoreCase))
            ?? datasetsDoc.Root;
        if (dataRoot is null) return;

        var path = new List<string>();
        foreach (XElement child in dataRoot.Elements())
            WalkDataElement(child, path, skipTopWrapper: false, byPath, byName);

        // 若 <xfa:data> 只有單一根子節點（常見如 <form1>），額外註冊去除頂層包裝後的相對路徑以對齊不同模板寫法
        List<XElement> topChildren = [.. dataRoot.Elements()];
        if (topChildren.Count == 1)
        {
            foreach (XElement grand in topChildren[0].Elements())
                WalkDataElement(grand, [], skipTopWrapper: true, byPath, byName);
        }
    }

    private static void WalkDataElement(
        XElement el,
        List<string> path,
        bool skipTopWrapper,
        Dictionary<string, string> byPath,
        Dictionary<string, string> byName)
    {
        path.Add(el.Name.LocalName);
        if (!el.HasElements)
        {
            string fullPath = string.Join('.', path);
            if (!byPath.ContainsKey(fullPath))
                byPath[fullPath] = el.Value;
            if (!skipTopWrapper && !byName.ContainsKey(el.Name.LocalName))
                byName[el.Name.LocalName] = el.Value;
        }
        else
        {
            foreach (XElement child in el.Elements())
                WalkDataElement(child, path, skipTopWrapper, byPath, byName);
        }
        path.RemoveAt(path.Count - 1);
    }

    private static void CollectTemplateFields(
        XDocument templateDoc,
        Dictionary<string, string> byPath,
        Dictionary<string, string> byName,
        List<PdfXfaFieldInfo> fields)
    {
        if (templateDoc.Root is null) return;
        WalkTemplateElement(templateDoc.Root, [], byPath, byName, fields, hasParentX: false, parentXPt: 0.0, parentYPt: 0.0);
    }

    private static void WalkTemplateElement(
        XElement el,
        List<string> path,
        Dictionary<string, string> byPath,
        Dictionary<string, string> byName,
        List<PdfXfaFieldInfo> fields,
        bool hasParentX,
        double parentXPt,
        double parentYPt)
    {
        string local = el.Name.LocalName;
        string? nameAttr = (string?)el.Attribute("name");
        bool pushed = false;
        if (local is "subform" or "field" or "exclGroup" && !string.IsNullOrWhiteSpace(nameAttr))
        {
            path.Add(nameAttr.Trim());
            pushed = true;
        }

        double? rawX = ParseXfaLengthPt((string?)el.Attribute("x"));
        double? rawY = ParseXfaLengthPt((string?)el.Attribute("y"));

        if (string.Equals(local, "field", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(nameAttr))
        {
            string fieldName = nameAttr.Trim();
            string fieldPath = string.Join('.', path);
            string? val = null;
            if (!byPath.TryGetValue(fieldPath, out val) && !byName.TryGetValue(fieldName, out val))
            {
                XElement? inlineVal = el.Elements().FirstOrDefault(c => string.Equals(c.Name.LocalName, "value", StringComparison.OrdinalIgnoreCase));
                val = inlineVal?.Elements().FirstOrDefault()?.Value ?? inlineVal?.Value;
            }

            string fieldType = el.Elements()
                .FirstOrDefault(c => string.Equals(c.Name.LocalName, "ui", StringComparison.OrdinalIgnoreCase))?
                .Elements().FirstOrDefault()?.Name.LocalName ?? "textEdit";

            double? effectiveX = rawX.HasValue ? parentXPt + rawX.Value : (hasParentX ? parentXPt : null);
            double? effectiveY = rawY.HasValue ? parentYPt + rawY.Value : null;

            fields.Add(new PdfXfaFieldInfo(
                fieldName,
                fieldPath,
                string.IsNullOrEmpty(val) ? null : val,
                fieldType,
                effectiveX,
                effectiveY,
                ParseXfaLengthPt((string?)el.Attribute("w")),
                ParseXfaLengthPt((string?)el.Attribute("h"))));
        }
        else
        {
            bool isContainer = local is "subform" or "area" or "exclGroup";
            bool nextHasX = hasParentX || (isContainer && rawX.HasValue);
            double nextX = isContainer && rawX.HasValue ? parentXPt + rawX.Value : parentXPt;
            double nextY = isContainer && rawY.HasValue ? parentYPt + rawY.Value : parentYPt;

            foreach (XElement child in el.Elements())
                WalkTemplateElement(child, path, byPath, byName, fields, nextHasX, nextX, nextY);
        }

        if (pushed)
            path.RemoveAt(path.Count - 1);
    }

    private static void ApplyValuesToDatasetsXml(XDocument xDoc, IReadOnlyDictionary<string, string> fieldValues)
    {
        XElement dataRoot = xDoc.Descendants()
            .FirstOrDefault(e => string.Equals(e.Name.LocalName, "data", StringComparison.OrdinalIgnoreCase))
            ?? xDoc.Root
            ?? throw new InvalidOperationException("Invalid XFA datasets XML document.");

        XElement formRoot = dataRoot.Elements().FirstOrDefault() ?? dataRoot;

        foreach (KeyValuePair<string, string> kvp in fieldValues)
        {
            if (string.IsNullOrWhiteSpace(kvp.Key))
                continue;

            string[] parts = kvp.Key.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length == 0)
                continue;

            XElement? matched = FindDatasetElementByPathOrName(dataRoot, formRoot, parts);
            if (matched is not null)
            {
                matched.Value = kvp.Value ?? string.Empty;
            }
            else
            {
                CreateOrUpdatePath(formRoot, parts, kvp.Value ?? string.Empty);
            }
        }
    }

    private static XElement? FindDatasetElementByPathOrName(XElement dataRoot, XElement formRoot, string[] parts)
    {
        // 先嘗試完整路徑比對（支援由 formRoot 或 dataRoot 起始）
        foreach (XElement root in new[] { dataRoot, formRoot })
        {
            XElement? cur = root;
            int startIdx = string.Equals(cur.Name.LocalName, parts[0], StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            for (int i = startIdx; i < parts.Length && cur is not null; i++)
                cur = cur.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, parts[i], StringComparison.OrdinalIgnoreCase));

            if (cur is not null && (startIdx < parts.Length || string.Equals(root.Name.LocalName, parts[0], StringComparison.OrdinalIgnoreCase)))
                return cur;
        }

        if (parts.Length > 1)
            return null;

        string leafName = parts[0];
        return dataRoot.Descendants().FirstOrDefault(e =>
            !e.HasElements && string.Equals(e.Name.LocalName, leafName, StringComparison.OrdinalIgnoreCase));
    }

    private static void CreateOrUpdatePath(XElement container, string[] parts, string value)
    {
        XElement cur = container;
        int start = string.Equals(cur.Name.LocalName, parts[0], StringComparison.OrdinalIgnoreCase) && parts.Length > 1 ? 1 : 0;
        for (int i = start; i < parts.Length; i++)
        {
            XElement? next = cur.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, parts[i], StringComparison.OrdinalIgnoreCase));
            if (next is null)
            {
                next = new XElement(parts[i]);
                cur.Add(next);
            }
            cur = next;
        }
        cur.Value = value;
    }

    private static double? ParseXfaLengthPt(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string s = raw.Trim();
        double mult = 1.0;
        if (s.EndsWith("in", StringComparison.OrdinalIgnoreCase)) { mult = 72.0; s = s[..^2]; }
        else if (s.EndsWith("mm", StringComparison.OrdinalIgnoreCase)) { mult = 72.0 / 25.4; s = s[..^2]; }
        else if (s.EndsWith("cm", StringComparison.OrdinalIgnoreCase)) { mult = 72.0 / 2.54; s = s[..^2]; }
        else if (s.EndsWith("pt", StringComparison.OrdinalIgnoreCase)) { mult = 1.0; s = s[..^2]; }

        if (!double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ||
            !double.IsFinite(v))
        {
            return null;
        }

        double scaled = v * mult;
        return double.IsFinite(scaled) ? scaled : null;
    }

    private static List<int> ExtractTemplateFieldPageIndices(byte[] pdfBytes, int expectedCount)
    {
        var pageIndices = new List<int>(expectedCount);
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);
        if (!TryLocateXfaEntry(doc, out PdfObject? rawXfa))
            return pageIndices;

        var packets = new List<(string Name, int ObjNum, XDocument Doc)>();
        LoadXfaPackets(doc, rawXfa!, packets);
        XDocument? templateDoc = packets.FirstOrDefault(p => string.Equals(p.Name, "template", StringComparison.OrdinalIgnoreCase)).Doc;
        if (templateDoc is null && packets.Count == 1)
            templateDoc = FindPacketSubtree(packets[0].Doc, "template");
        if (templateDoc?.Root is null)
            return pageIndices;

        int currentPage = 0;
        bool seenAnyFieldOnPage = false;
        WalkTemplatePages(templateDoc.Root, ref currentPage, ref seenAnyFieldOnPage, pageIndices);
        return pageIndices;
    }

    private static void WalkTemplatePages(XElement el, ref int currentPage, ref bool seenAnyFieldOnPage, List<int> pageIndices)
    {
        string local = el.Name.LocalName;
        if (string.Equals(local, "breakBefore", StringComparison.OrdinalIgnoreCase) &&
            string.Equals((string?)el.Attribute("targetType"), "pageArea", StringComparison.OrdinalIgnoreCase) &&
            seenAnyFieldOnPage)
        {
            currentPage++;
            seenAnyFieldOnPage = false;
        }

        if (string.Equals(local, "field", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace((string?)el.Attribute("name")))
        {
            pageIndices.Add(currentPage);
            seenAnyFieldOnPage = true;
            return;
        }

        foreach (XElement child in el.Elements())
        {
            WalkTemplatePages(child, ref currentPage, ref seenAnyFieldOnPage, pageIndices);
        }

        if (string.Equals(local, "breakAfter", StringComparison.OrdinalIgnoreCase) &&
            string.Equals((string?)el.Attribute("targetType"), "pageArea", StringComparison.OrdinalIgnoreCase) &&
            seenAnyFieldOnPage)
        {
            currentPage++;
            seenAnyFieldOnPage = false;
        }
    }

    private static List<List<(PdfXfaFieldInfo Field, double X, double Y, double W, double H)>> PaginatePositionedFields(
        IReadOnlyList<PdfXfaFieldInfo> fields,
        List<int> fieldPageIndices,
        PdfPageSize pageSize,
        PdfMargins margins,
        PdfXfaFlattenOptions opts)
    {
        var pages = new List<List<(PdfXfaFieldInfo, double, double, double, double)>>();
        double contentW = Math.Max(120.0, pageSize.WidthPt - margins.LeftPt - margins.RightPt);
        double maxUsableBottom = Math.Max(margins.TopPt + 40.0, pageSize.HeightPt - margins.BottomPt);
        double fallbackY = margins.TopPt + 28.0;
        int prevTemplatePage = 0;

        for (int i = 0; i < fields.Count; i++)
        {
            PdfXfaFieldInfo field = fields[i];
            int templatePage = i < fieldPageIndices.Count ? fieldPageIndices[i] : prevTemplatePage;
            if (templatePage > prevTemplatePage)
            {
                fallbackY = margins.TopPt + 28.0;
                prevTemplatePage = templatePage;
            }

            double x = field.XPt is double fx && double.IsFinite(fx) ? Math.Max(0.0, fx) : margins.LeftPt;
            double y = field.YPt is double fy && double.IsFinite(fy) ? Math.Max(0.0, fy) : fallbackY;
            double w = field.WidthPt is double fw && double.IsFinite(fw) && fw > 4.0 ? fw : Math.Min(220.0, contentW * 0.6);
            double h = field.HeightPt is double fh && double.IsFinite(fh) && fh > 4.0 ? fh : Math.Max(18.0, opts.FontSizePt * 1.9);

            const int maxOverflowPages = 100;
            const int maxTotalPages = 500;
            int targetPage = Math.Min(templatePage, maxTotalPages - 1);
            if (y + h > maxUsableBottom && pageSize.HeightPt > 1.0)
            {
                if (y < maxUsableBottom)
                {
                    targetPage = Math.Min(targetPage + 1, maxTotalPages - 1);
                    y = margins.TopPt;
                }
                else
                {
                    int overflowPages = (int)Math.Min(maxOverflowPages, Math.Floor(y / maxUsableBottom));
                    targetPage = Math.Min(targetPage + Math.Max(1, overflowPages), maxTotalPages - 1);
                    double usableSpan = Math.Max(20.0, maxUsableBottom - margins.TopPt);
                    y = margins.TopPt + (y % usableSpan);
                }
            }

            while (pages.Count <= targetPage)
                pages.Add([]);

            pages[targetPage].Add((field, x, y, w, h));
            fallbackY = Math.Max(fallbackY, y + h + 20.0);
        }

        if (pages.Count == 0)
            pages.Add([]);
        return pages;
    }

    private static bool TryFlattenOverStaticBackground(
        byte[] pdfBytes,
        IReadOnlyList<PdfXfaFieldInfo> fields,
        List<int> fieldPageIndices,
        PdfXfaFlattenOptions opts,
        out byte[]? resultBytes)
    {
        resultBytes = null;
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);
        if (doc.IsEncrypted || doc.PageCount == 0 || doc.CatalogObjectNumber <= 0 || doc.Catalog is null)
            return false;

        bool hasRealStaticContent = false;
        for (int p = 1; p <= doc.PageCount; p++)
        {
            PdfReaderPage page = doc.GetPage(p);
            if (!page.PageDict.TryGet("Contents", out PdfObject? rawContents) || rawContents is PdfNull)
                continue;
            string pageText = page.ExtractText();
            if (pageText.Contains("Please wait...", StringComparison.OrdinalIgnoreCase) &&
                pageText.Contains("PDF viewer", StringComparison.OrdinalIgnoreCase))
            {
                return false; // Adobe XFA placeholder stub — synthesize pages instead
            }
            hasRealStaticContent = true;
        }

        if (!hasRealStaticContent)
            return false;

        // Clone PDF without interactive /AcroForm, /XFA, /NeedsRendering, or /Subtype /Widget annotations, then stamp field values onto the static pages
        SortedDictionary<int, byte[]> objects = PdfOverlaySupport.CloneAllNonMetaObjects(doc, out int nextId);
        var catalogEntries = new Dictionary<string, PdfObject>(doc.Catalog.Entries, StringComparer.Ordinal);
        catalogEntries.Remove("NeedsRendering");
        if (catalogEntries.TryGetValue("AcroForm", out PdfObject? rawAcro) && rawAcro is PdfIndirectRef acroRef && acroRef.ObjectNumber > 0)
            objects.Remove(acroRef.ObjectNumber);
        catalogEntries.Remove("AcroForm");
        objects[doc.CatalogObjectNumber] = PdfObjectSerializer.SerializeObjectBytes(new PdfDict(catalogEntries));

        for (int p = 1; p <= doc.PageCount; p++)
        {
            PdfReaderPage page = doc.GetPage(p);
            if (page.ObjectNumber <= 0 || !page.PageDict.TryGet("Annots", out PdfObject? rawAnnots) || doc.ResolveArray(rawAnnots) is not { } annotArr)
                continue;

            var kept = new List<PdfObject>();
            bool removedAny = false;
            foreach (PdfObject aItem in annotArr.Items)
            {
                if (doc.ResolveDict(aItem) is { } ad && string.Equals(ad.GetName("Subtype"), "Widget", StringComparison.Ordinal))
                {
                    if (aItem is PdfIndirectRef wRef && wRef.ObjectNumber > 0)
                        objects.Remove(wRef.ObjectNumber);
                    removedAny = true;
                    continue;
                }
                kept.Add(aItem);
            }

            if (removedAny)
            {
                var pEntries = new Dictionary<string, PdfObject>(page.PageDict.Entries, StringComparer.Ordinal);
                if (kept.Count > 0) pEntries["Annots"] = new PdfArray(kept);
                else pEntries.Remove("Annots");
                objects[page.ObjectNumber] = PdfObjectSerializer.SerializeObjectBytes(new PdfDict(pEntries));
            }
        }

        byte[] strippedBase = PdfOverlaySupport.FinalizeFullRewrite(doc, objects, ref nextId, preserveClassicXref: false);

        var patches = new List<PdfTextPatch>(fields.Count);
        using PdfReaderDocument baseDoc = PdfReaderDocument.Open(strippedBase);
        for (int i = 0; i < fields.Count; i++)
        {
            PdfXfaFieldInfo field = fields[i];
            if (string.IsNullOrEmpty(field.Value)) continue;
            int pageNum = Math.Clamp((i < fieldPageIndices.Count ? fieldPageIndices[i] : 0) + 1, 1, baseDoc.PageCount);
            PdfReaderPage page = baseDoc.GetPage(pageNum);
            double pageW = Math.Max(1.0, page.WidthPt);
            double pageH = Math.Max(1.0, page.HeightPt);
            double maxX = Math.Max(0.0, pageW - 4.0);
            double maxY = Math.Max(0.0, pageH - 4.0);
            double rawX = field.XPt is double fx && double.IsFinite(fx) ? fx : 36.0;
            double rawY = field.YPt is double fy && double.IsFinite(fy) ? fy : 36.0;
            double x = Math.Clamp(rawX, 0.0, maxX);
            double y = Math.Clamp(rawY, 0.0, maxY);
            double maxW = Math.Max(1.0, pageW - x);
            double maxH = Math.Max(1.0, pageH - y);
            double rawW = field.WidthPt is double fw && double.IsFinite(fw) ? fw : 160.0;
            double rawH = field.HeightPt is double fh && double.IsFinite(fh) ? fh : Math.Max(16.0, opts.FontSizePt * 1.6);
            double w = Math.Clamp(rawW, Math.Min(4.0, maxW), maxW);
            double h = Math.Clamp(rawH, Math.Min(4.0, maxH), maxH);
            patches.Add(new PdfTextPatch(
                pageNum,
                x / pageW,
                y / pageH,
                w / pageW,
                h / pageH,
                field.Value,
                FontSizePt: opts.FontSizePt,
                DrawBackgroundCover: false));
        }

        resultBytes = patches.Count > 0 ? PdfTextPatcher.Apply(strippedBase, patches) : strippedBase;
        return true;
    }
}
