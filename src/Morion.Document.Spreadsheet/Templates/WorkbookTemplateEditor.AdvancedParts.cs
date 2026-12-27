using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Core;
using Morion.Document.Diagrams;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Templates;

public sealed partial class WorkbookTemplateEditor
{
    private static readonly XNamespace Dgm = SpreadsheetAdvancedPartsXmlWriter.Dgm;

    /// <summary>
    /// Inserts an offline SmartArt diagram (<c>dgm:*</c> ×5 parts) onto <paramref name="sheetName"/> anchored
    /// between <paramref name="fromCell"/> and <paramref name="toCell"/>.
    /// </summary>
    public WorkbookTemplateEditor AddSmartArt(
        string sheetName,
        SmartArtDiagramModel model,
        string fromCell = "B2",
        string toCell = "I14",
        string? name = null) =>
        AddSmartArt(sheetName, model, SpreadsheetDrawingAnchor.TwoCell(fromCell, toCell), name);

    /// <summary>
    /// Inserts an offline SmartArt diagram (<c>dgm:*</c> ×5 parts) onto <paramref name="sheetName"/> using an explicit anchor.
    /// </summary>
    public WorkbookTemplateEditor AddSmartArt(
        string sheetName,
        SmartArtDiagramModel model,
        SpreadsheetDrawingAnchor anchor,
        string? name = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(anchor);

        string sheetPart = ResolveWorksheetPartPath(sheetName);
        (string drawingPart, XDocument drawingDoc) = EnsureWorksheetDrawingPart(sheetPart);

        int dgmNum = FindNextUnusedPartNumber("xl/diagrams/data", ".xml");
        string seq = dgmNum.ToString(CultureInfo.InvariantCulture);
        SmartArtPackageParts parts = SmartArtXmlCodec.BuildParts(model);

        string dataPart = $"xl/diagrams/data{seq}.xml";
        string layoutPart = $"xl/diagrams/layout{seq}.xml";
        string colorsPart = $"xl/diagrams/colors{seq}.xml";
        string stylePart = $"xl/diagrams/quickStyle{seq}.xml";
        string dgmDrawingPart = $"xl/diagrams/drawing{seq}.xml";

        _package.XmlParts[dataPart] = ParseUtf8XDocument(parts.DataXml);
        _package.XmlParts[layoutPart] = ParseUtf8XDocument(parts.LayoutXml);
        _package.XmlParts[colorsPart] = ParseUtf8XDocument(parts.ColorsXml);
        _package.XmlParts[stylePart] = ParseUtf8XDocument(parts.QuickStyleXml);
        _package.XmlParts[dgmDrawingPart] = ParseUtf8XDocument(parts.DrawingXml);

        _package.SetOverrideContentType(dataPart, SmartArtXmlCodec.DataContentType);
        _package.SetOverrideContentType(layoutPart, SmartArtXmlCodec.LayoutContentType);
        _package.SetOverrideContentType(colorsPart, SmartArtXmlCodec.ColorsContentType);
        _package.SetOverrideContentType(stylePart, SmartArtXmlCodec.QuickStyleContentType);
        _package.SetOverrideContentType(dgmDrawingPart, SmartArtXmlCodec.DrawingContentType);

        string dmRid = _package.AddRelationship(drawingPart, SmartArtXmlCodec.DataRelType, $"../diagrams/data{seq}.xml");
        string loRid = _package.AddRelationship(drawingPart, SmartArtXmlCodec.LayoutRelType, $"../diagrams/layout{seq}.xml");
        string qsRid = _package.AddRelationship(drawingPart, SmartArtXmlCodec.QuickStyleRelType, $"../diagrams/quickStyle{seq}.xml");
        string csRid = _package.AddRelationship(drawingPart, SmartArtXmlCodec.ColorsRelType, $"../diagrams/colors{seq}.xml");
        _ = _package.AddRelationship(drawingPart, SmartArtXmlCodec.DrawingRelType, $"../diagrams/drawing{seq}.xml");

        uint nextId = FindNextDrawingShapeId(drawingDoc.Root!);
        string displayName = OoxmlXmlSecurity.StripInvalidXmlChars(
            string.IsNullOrWhiteSpace(name) ? $"Diagram {seq}" : name.Trim());

        var frame = new XElement(Xdr + "graphicFrame",
            new XAttribute("macro", string.Empty),
            new XElement(Xdr + "nvGraphicFramePr",
                new XElement(Xdr + "cNvPr",
                    new XAttribute("id", nextId.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("name", displayName)),
                new XElement(Xdr + "cNvGraphicFramePr")),
            new XElement(Xdr + "xfrm",
                new XElement(A + "off", new XAttribute("x", "0"), new XAttribute("y", "0")),
                new XElement(A + "ext", new XAttribute("cx", "0"), new XAttribute("cy", "0"))),
            new XElement(A + "graphic",
                new XElement(A + "graphicData",
                    new XAttribute("uri", SpreadsheetAdvancedPartsXmlWriter.DiagramUri),
                    new XElement(Dgm + "relIds",
                        new XAttribute(XNamespace.Xmlns + "dgm", Dgm.NamespaceName),
                        new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName),
                        new XAttribute(R + "dm", dmRid),
                        new XAttribute(R + "lo", loRid),
                        new XAttribute(R + "qs", qsRid),
                        new XAttribute(R + "cs", csRid)))));

        drawingDoc.Root!.Add(SpreadsheetDrawingsXmlWriter.WrapInAnchor(anchor, frame, Xdr));
        _package.MarkDirty(drawingPart);
        return this;
    }

    /// <summary>
    /// Updates the text of content node <paramref name="nodeIndex"/> inside SmartArt diagram
    /// <paramref name="diagramIndex"/> on <paramref name="sheetName"/>, synchronizing both <c>dgm:dataModel</c>
    /// and its companion fallback <c>dsp:drawing</c> part.
    /// </summary>
    public WorkbookTemplateEditor UpdateSmartArtNodeText(
        string sheetName,
        int diagramIndex,
        int nodeIndex,
        string newText)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(diagramIndex);
        ArgumentOutOfRangeException.ThrowIfNegative(nodeIndex);
        ArgumentNullException.ThrowIfNull(newText);

        string sheetPart = ResolveWorksheetPartPath(sheetName);
        string? drawingPart = FindLinkedSheetPartByRelSuffix(sheetPart, "/drawing");
        if (drawingPart is null ||
            !_package.XmlParts.TryGetValue(drawingPart, out XDocument? drawingDoc) ||
            drawingDoc.Root is null)
        {
            throw new InvalidOperationException($"Worksheet '{sheetName}' does not contain a drawing part with SmartArt diagrams.");
        }

        List<XElement> relIdsList = drawingDoc.Root.Descendants()
            .Where(e => e.Name.LocalName == "relIds")
            .ToList();
        if (diagramIndex >= relIdsList.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(diagramIndex),
                diagramIndex,
                $"Worksheet '{sheetName}' contains only {relIdsList.Count} SmartArt diagram(s).");
        }

        XElement relIds = relIdsList[diagramIndex];
        string? dmRid = (string?)relIds.Attribute(R + "dm");
        if (string.IsNullOrEmpty(dmRid))
        {
            throw new InvalidDataException($"SmartArt diagram {diagramIndex} is missing r:dm relationship reference.");
        }

        string drawingRelsPath = TemplatePackage.BuildRelsPath(drawingPart);
        XDocument drawingRels = _package.GetRequiredXml(drawingRelsPath);
        string drawingDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(drawingRelsPath);

        string? dataPart = null;
        string? companionDrawingPart = null;
        string? fallbackDrawingPart = null;
        var diagramDrawings = new List<string>();

        foreach (XElement rel in drawingRels.Descendants().Where(e => e.Name.LocalName == "Relationship"))
        {
            string? id = (string?)rel.Attribute("Id");
            string? type = (string?)rel.Attribute("Type");
            string? target = (string?)rel.Attribute("Target");
            if (string.IsNullOrEmpty(target)) continue;

            string resolved = OoxmlPackageValidator.ResolveTargetPath(drawingDir, target);
            if (string.Equals(id, dmRid, StringComparison.Ordinal))
            {
                dataPart = resolved;
            }
            else if (!string.IsNullOrEmpty(type) && type.EndsWith("/diagramDrawing", StringComparison.OrdinalIgnoreCase))
            {
                diagramDrawings.Add(resolved);
            }
        }

        if (string.IsNullOrEmpty(dataPart) || !_package.XmlParts.TryGetValue(dataPart, out XDocument? dataDoc))
        {
            throw new InvalidDataException($"SmartArt data part referenced by '{dmRid}' was not found in workbook.");
        }

        string dataSuffix = ExtractTrailingDigits(Path.GetFileNameWithoutExtension(dataPart));
        for (int i = 0; i < diagramDrawings.Count; i++)
        {
            string candidate = diagramDrawings[i];
            if (!string.IsNullOrEmpty(dataSuffix) &&
                string.Equals(ExtractTrailingDigits(Path.GetFileNameWithoutExtension(candidate)), dataSuffix, StringComparison.Ordinal))
            {
                companionDrawingPart = candidate;
                break;
            }
            fallbackDrawingPart ??= candidate;
        }
        companionDrawingPart ??= fallbackDrawingPart;

        XDocument? dgmDrawingDoc = companionDrawingPart is not null &&
                                   _package.XmlParts.TryGetValue(companionDrawingPart, out XDocument? loadedDgmDraw)
            ? loadedDgmDraw
            : null;

        if (!SmartArtXmlCodec.UpdateNodeText(dataDoc, dgmDrawingDoc, nodeIndex, newText))
        {
            throw new ArgumentOutOfRangeException(
                nameof(nodeIndex),
                nodeIndex,
                $"SmartArt diagram {diagramIndex} does not contain content node at index {nodeIndex}.");
        }

        _package.MarkDirty(dataPart);
        if (companionDrawingPart is not null && dgmDrawingDoc is not null)
        {
            _package.MarkDirty(companionDrawingPart);
        }

        return this;
    }

    /// <summary>
    /// Attaches a typed Rich Data Value record (<c>xl/richData/rdrichvalue.xml</c> + <c>rdrichvaluestructure.xml</c>
    /// + <c>xl/metadata.xml</c> <c>XLRICHVALUE</c>) to <paramref name="cellRef"/> on <paramref name="sheetName"/>.
    /// </summary>
    public WorkbookTemplateEditor SetRichValue(
        string sheetName,
        string cellRef,
        string typeName,
        IReadOnlyList<(string Key, ExcelRichValueKeyType Type, string Value)> fields,
        string? fallbackText = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cellRef);
        ArgumentException.ThrowIfNullOrWhiteSpace(typeName);
        ArgumentNullException.ThrowIfNull(fields);
        if (fields.Count == 0)
        {
            throw new ArgumentException("At least one rich value field is required.", nameof(fields));
        }

        string sheetPart = ResolveWorksheetPartPath(sheetName);
        XDocument wsDoc = _package.GetRequiredXml(sheetPart);
        (int row1Based, int col1Based) = SpreadsheetReferenceHelper.ParseCellRef(cellRef);

        XNamespace xlrd = SpreadsheetRichDataXmlWriter.Xlrd;
        XDocument structDoc = GetOrCreateRichDataPart(
            SpreadsheetRichDataXmlWriter.PartRichValueStructure,
            SpreadsheetRichDataXmlWriter.CtRichValueStructure,
            SpreadsheetRichDataXmlWriter.RelRichValueStructure,
            "richData/rdrichvaluestructure.xml",
            xlrd + "rvStructures");
        XDocument dataDoc = GetOrCreateRichDataPart(
            SpreadsheetRichDataXmlWriter.PartRichValue,
            SpreadsheetRichDataXmlWriter.CtRichValue,
            SpreadsheetRichDataXmlWriter.RelRichValue,
            "richData/rdrichvalue.xml",
            xlrd + "rvData");

        string cleanType = OoxmlXmlSecurity.StripInvalidXmlChars(typeName.Trim());
        int structIndex = FindOrAppendRichValueStructure(structDoc.Root!, xlrd, cleanType, fields);
        _package.MarkDirty(SpreadsheetRichDataXmlWriter.PartRichValueStructure);

        var rvEl = new XElement(xlrd + "rv",
            new XAttribute("s", structIndex.ToString(CultureInfo.InvariantCulture)));
        if (fallbackText is not null)
        {
            rvEl.Add(new XElement(xlrd + "fb",
                new XAttribute("t", "s"),
                OoxmlXmlSecurity.StripInvalidXmlChars(fallbackText)));
        }

        for (int i = 0; i < fields.Count; i++)
        {
            rvEl.Add(new XElement(xlrd + "v", OoxmlXmlSecurity.StripInvalidXmlChars(fields[i].Value ?? string.Empty)));
        }

        dataDoc.Root!.Add(rvEl);
        int totalRichRecords = dataDoc.Root.Elements().Count(e => e.Name.LocalName == "rv");
        dataDoc.Root.SetAttributeValue("count", totalRichRecords.ToString(CultureInfo.InvariantCulture));
        _package.MarkDirty(SpreadsheetRichDataXmlWriter.PartRichValue);

        UpdateCombinedWorkbookMetadata(totalRichRecords);

        XElement cell = GetOrCreateCell(wsDoc, row1Based, col1Based);
        MaterializeSharedFormulaSlavesIfMaster(wsDoc, cell);
        if (fallbackText is not null)
        {
            WriteCellValue(cell, fallbackText);
        }
        else if (cell.Element(S + "v") is null && cell.Element(S + "is") is null && cell.Element(S + "f") is null)
        {
            WriteCellValue(cell, fields[0].Value ?? cleanType);
        }

        cell.SetAttributeValue("vm", totalRichRecords.ToString(CultureInfo.InvariantCulture));
        UpdateWorksheetDimension(wsDoc.Root!, row1Based, col1Based);
        _package.MarkDirty(sheetPart);
        InvalidateCalcChain();
        return this;
    }

    /// <summary>
    /// Convenience overload attaching string-typed key-value Rich Data fields to <paramref name="cellRef"/>.
    /// </summary>
    public WorkbookTemplateEditor SetRichValue(
        string sheetName,
        string cellRef,
        string typeName,
        IReadOnlyDictionary<string, string> stringFields,
        string? fallbackText = null)
    {
        ArgumentNullException.ThrowIfNull(stringFields);
        var list = new List<(string Key, ExcelRichValueKeyType Type, string Value)>(stringFields.Count);
        foreach (KeyValuePair<string, string> kvp in stringFields)
        {
            list.Add((kvp.Key, ExcelRichValueKeyType.String, kvp.Value));
        }

        return SetRichValue(sheetName, cellRef, typeName, list, fallbackText);
    }

    /// <summary>Adds an <c>&lt;ignoredErrors&gt;&lt;ignoredError&gt;</c> suppression rule to <paramref name="sheetName"/>.</summary>
    public WorkbookTemplateEditor AddIgnoredError(string sheetName, Action<ExcelIgnoredErrorOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var opts = new ExcelIgnoredErrorOptions();
        configure(opts);
        return AddIgnoredError(sheetName, opts);
    }

    /// <summary>Adds a preconfigured <c>&lt;ignoredError&gt;</c> suppression rule to <paramref name="sheetName"/>.</summary>
    public WorkbookTemplateEditor AddIgnoredError(string sheetName, ExcelIgnoredErrorOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Sqref);

        string sheetPart = ResolveWorksheetPartPath(sheetName);
        XElement wsRoot = _package.GetRequiredXml(sheetPart).Root
            ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        XElement? container = wsRoot.Element(S + "ignoredErrors");
        if (container is null)
        {
            container = new XElement(S + "ignoredErrors");
            TemplateXmlHelpers.InsertElementInSchemaOrder(wsRoot, container, WorksheetChildOrder);
        }

        container.Add(SpreadsheetAdvancedPartsXmlWriter.BuildIgnoredErrorElement(options, S));
        _package.MarkDirty(sheetPart);
        return this;
    }

    /// <summary>Removes all <c>&lt;ignoredErrors&gt;</c> entries from <paramref name="sheetName"/>.</summary>
    public WorkbookTemplateEditor RemoveIgnoredErrors(string sheetName)
    {
        string sheetPart = ResolveWorksheetPartPath(sheetName);
        XElement wsRoot = _package.GetRequiredXml(sheetPart).Root
            ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        XElement? existing = wsRoot.Element(S + "ignoredErrors");
        if (existing is not null)
        {
            existing.Remove();
            _package.MarkDirty(sheetPart);
        }

        return this;
    }

    /// <summary>Adds or replaces a What-If Analysis <c>&lt;scenario&gt;</c> on <paramref name="sheetName"/>.</summary>
    public WorkbookTemplateEditor AddScenario(string sheetName, Action<ExcelScenarioOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var opts = new ExcelScenarioOptions();
        configure(opts);
        return AddScenario(sheetName, opts);
    }

    /// <summary>Adds or replaces a preconfigured What-If Analysis <c>&lt;scenario&gt;</c> on <paramref name="sheetName"/>.</summary>
    public WorkbookTemplateEditor AddScenario(string sheetName, ExcelScenarioOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Name);
        if (options.InputCells.Count == 0)
        {
            throw new ArgumentException("Scenario must contain at least one input cell.", nameof(options));
        }

        string sheetPart = ResolveWorksheetPartPath(sheetName);
        XElement wsRoot = _package.GetRequiredXml(sheetPart).Root
            ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        XElement? container = wsRoot.Element(S + "scenarios");
        if (container is null)
        {
            container = new XElement(S + "scenarios");
            TemplateXmlHelpers.InsertElementInSchemaOrder(wsRoot, container, WorksheetChildOrder);
        }

        string targetName = options.Name.Trim();
        container.Elements(S + "scenario")
            .Where(sc => string.Equals((string?)sc.Attribute("name"), targetName, StringComparison.OrdinalIgnoreCase))
            .Remove();
        container.Add(SpreadsheetAdvancedPartsXmlWriter.BuildScenarioElement(options, S));
        _package.MarkDirty(sheetPart);
        return this;
    }

    /// <summary>Removes the named What-If Analysis scenario from <paramref name="sheetName"/>, if present.</summary>
    public WorkbookTemplateEditor RemoveScenario(string sheetName, string scenarioName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scenarioName);
        string sheetPart = ResolveWorksheetPartPath(sheetName);
        XElement wsRoot = _package.GetRequiredXml(sheetPart).Root
            ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        XElement? container = wsRoot.Element(S + "scenarios");
        if (container is null) return this;

        List<XElement> matches = container.Elements(S + "scenario")
            .Where(sc => string.Equals((string?)sc.Attribute("name"), scenarioName.Trim(), StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (matches.Count > 0)
        {
            foreach (XElement m in matches) m.Remove();
            if (!container.HasElements) container.Remove();
            _package.MarkDirty(sheetPart);
        }

        return this;
    }

    /// <summary>Sets or replaces the workbook OPC package thumbnail (<c>docProps/thumbnail.*</c>).</summary>
    public WorkbookTemplateEditor SetThumbnail(byte[] imageBytes)
    {
        ArgumentNullException.ThrowIfNull(imageBytes);
        if (imageBytes.Length == 0)
        {
            throw new ArgumentException("Thumbnail image bytes cannot be empty.", nameof(imageBytes));
        }

        List<string> oldThumbs = _package.BinaryParts.Keys
            .Where(k => k.StartsWith("docProps/thumbnail.", StringComparison.OrdinalIgnoreCase))
            .ToList();
        for (int i = 0; i < oldThumbs.Count; i++)
        {
            _package.BinaryParts.Remove(oldThumbs[i]);
        }

        RemoveRootRelationshipByType(OoxmlThumbnailCodec.ThumbnailRelType);

        string partPath = OoxmlThumbnailCodec.ResolveThumbnailPartPath(imageBytes, out string contentType);
        string ext = Path.GetExtension(partPath).TrimStart('.');
        _package.BinaryParts[partPath] = (byte[])imageBytes.Clone();
        _package.EnsureDefaultContentType(ext, contentType);
        EnsureRootRelationshipExists(OoxmlThumbnailCodec.ThumbnailRelType, partPath);
        return this;
    }

    private XDocument GetOrCreateRichDataPart(
        string partPath,
        string contentType,
        string relType,
        string wbRelativeTarget,
        XName rootName)
    {
        if (_package.XmlParts.TryGetValue(partPath, out XDocument? existing) && existing.Root is not null)
        {
            return existing;
        }

        var doc = new XDocument(
            new XDeclaration("1.0", "utf-8", "yes"),
            new XElement(rootName,
                new XAttribute(XNamespace.Xmlns + "xlrd", SpreadsheetRichDataXmlWriter.Xlrd.NamespaceName),
                new XAttribute("count", "0")));
        _package.XmlParts[partPath] = doc;
        _package.SetOverrideContentType(partPath, contentType);
        EnsureWorkbookRelationshipExists(relType, wbRelativeTarget);
        return doc;
    }

    private static int FindOrAppendRichValueStructure(
        XElement structuresRoot,
        XNamespace xlrd,
        string cleanType,
        IReadOnlyList<(string Key, ExcelRichValueKeyType Type, string Value)> fields)
    {
        int idx = 0;
        foreach (XElement existing in structuresRoot.Elements().Where(e => e.Name.LocalName == "s"))
        {
            if (string.Equals((string?)existing.Attribute("t"), cleanType, StringComparison.Ordinal))
            {
                List<XElement> keys = existing.Elements().Where(e => e.Name.LocalName == "k").ToList();
                if (keys.Count == fields.Count)
                {
                    bool allMatch = true;
                    for (int k = 0; k < keys.Count; k++)
                    {
                        string expectedName = OoxmlXmlSecurity.StripInvalidXmlChars(fields[k].Key);
                        string expectedType = SpreadsheetRichDataXmlWriter.MapKeyType(fields[k].Type);
                        if (!string.Equals((string?)keys[k].Attribute("n"), expectedName, StringComparison.Ordinal) ||
                            !string.Equals((string?)keys[k].Attribute("t"), expectedType, StringComparison.Ordinal))
                        {
                            allMatch = false;
                            break;
                        }
                    }

                    if (allMatch) return idx;
                }
            }
            idx++;
        }

        var sEl = new XElement(xlrd + "s", new XAttribute("t", cleanType));
        for (int k = 0; k < fields.Count; k++)
        {
            sEl.Add(new XElement(xlrd + "k",
                new XAttribute("n", OoxmlXmlSecurity.StripInvalidXmlChars(fields[k].Key)),
                new XAttribute("t", SpreadsheetRichDataXmlWriter.MapKeyType(fields[k].Type))));
        }

        structuresRoot.Add(sEl);
        structuresRoot.SetAttributeValue("count", (idx + 1).ToString(CultureInfo.InvariantCulture));
        return idx;
    }

    private void UpdateCombinedWorkbookMetadata(int totalRichValueRecords)
    {
        bool hasDynamicArray = false;
        if (_package.XmlParts.TryGetValue(ExcelFormulaXmlCompatibility.MetadataPartPath, out XDocument? existingMeta) &&
            existingMeta.Root is not null)
        {
            hasDynamicArray = existingMeta.Root.Descendants().Any(e =>
                e.Name.LocalName == "metadataType" &&
                string.Equals((string?)e.Attribute("name"), "XLDAPR", StringComparison.OrdinalIgnoreCase));
        }

        _package.XmlParts[ExcelFormulaXmlCompatibility.MetadataPartPath] =
            SpreadsheetRichDataXmlWriter.BuildCombinedMetadataXml(hasDynamicArray, totalRichValueRecords, S);
        _package.SetOverrideContentType(ExcelFormulaXmlCompatibility.MetadataPartPath, ExcelFormulaXmlCompatibility.MetadataContentType);
        EnsureWorkbookRelationshipExists(ExcelFormulaXmlCompatibility.RelSheetMetadata, "metadata.xml");
        _package.MarkDirty(ExcelFormulaXmlCompatibility.MetadataPartPath);
    }

    private static XDocument ParseUtf8XDocument(string xml)
    {
        using var ms = new MemoryStream(Encoding.UTF8.GetBytes(xml), writable: false);
        return OoxmlXmlSecurity.LoadSecureXDocument(ms);
    }

    private static string ExtractTrailingDigits(string text)
    {
        int i = text.Length;
        while (i > 0 && char.IsAsciiDigit(text[i - 1])) i--;
        return i < text.Length ? text[i..] : string.Empty;
    }
}
