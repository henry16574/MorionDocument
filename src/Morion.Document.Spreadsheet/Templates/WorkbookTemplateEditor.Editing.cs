using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Media;
using Morion.Document.Spreadsheet;
using Morion.Document.Styling;

namespace Morion.Document.Templates;

public sealed partial class WorkbookTemplateEditor
{
    private const string RelWorksheet = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet";
    private const string RelStyles = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles";
    private const string RelDrawing = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing";
    private const string RelImage = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";
    private const string RelChart = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart";
    private const string RelTable = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/table";

    private const string WorksheetContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml";
    private const string StylesContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml";
    private const string DrawingContentType = "application/vnd.openxmlformats-officedocument.drawing+xml";
    private const string ChartContentType = "application/vnd.openxmlformats-officedocument.drawingml.chart+xml";
    private const string TableContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.table+xml";

    private static readonly string[] StylesChildOrder =
    {
        "numFmts", "fonts", "fills", "borders", "cellStyleXfs", "cellXfs", "cellStyles", "dxfs", "tableStyles", "extLst"
    };

    private static readonly string[] SheetPrChildOrder = { "tabColor", "outlinePr", "pageSetUpPr" };

    /// <summary>Performs the set metadata operation.</summary>
    public WorkbookTemplateEditor SetMetadata(Action<DocumentMetadata> configure)
    {
        TemplateEditingHelpers.ApplyMetadata(_package, configure);
        return this;
    }

    /// <summary>Performs the add sheet operation.</summary>
    public WorkbookTemplateEditor AddSheet(string name, Action<WorksheetBuilder>? configure = null)
    {
        var usedNames = new HashSet<string>(SheetNames, StringComparer.OrdinalIgnoreCase);
        string safeName = SpreadsheetReferenceHelper.SanitizeSheetName(name, usedNames, usedNames.Count + 1);

        var tempWb = new WorkbookBuilder();
        tempWb.AddSheet(safeName, ws => configure?.Invoke(ws));
        TemplatePackage tempPkg = TemplatePackage.Open(tempWb.ToBytes(), MainPartPath);

        int nextSheetNum = FindNextUnusedPartNumber("xl/worksheets/sheet", ".xml");
        string nextSheetStr = nextSheetNum.ToString(CultureInfo.InvariantCulture);
        string newSheetPart = $"xl/worksheets/sheet{nextSheetStr}.xml";
        XDocument newSheetDoc = new(tempPkg.GetRequiredXml("xl/worksheets/sheet1.xml"));
        newSheetDoc.Root?.Element(S + "sheetViews")?.Element(S + "sheetView")?.Attribute("tabSelected")?.Remove();

        (Dictionary<int, int> xfMap, Dictionary<int, int> dxfMap) = MergeStylesFrom(tempPkg);
        RemapSharedStringsAndStyles(newSheetDoc, tempPkg, xfMap, dxfMap);
        CopySheetDependencies(tempPkg, newSheetDoc, newSheetPart);

        _package.XmlParts[newSheetPart] = newSheetDoc;
        _package.SetOverrideContentType(newSheetPart, WorksheetContentType);

        string sheetRelId = _package.AddRelationship(MainPartPath, RelWorksheet, $"worksheets/sheet{nextSheetStr}.xml");
        XElement sheetsEl = _package.GetRequiredXml(MainPartPath).Root?.Element(S + "sheets")
            ?? throw new InvalidDataException("xl/workbook.xml is missing <sheets>.");

        int maxSheetId = 0;
        foreach (XElement sh in sheetsEl.Elements(S + "sheet"))
            if (int.TryParse((string?)sh.Attribute("sheetId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) && id > maxSheetId) maxSheetId = id;

        sheetsEl.Add(new XElement(S + "sheet",
            new XAttribute("name", safeName),
            new XAttribute("sheetId", (maxSheetId + 1).ToString(CultureInfo.InvariantCulture)),
            new XAttribute(R + "id", sheetRelId)));
        if (tempPkg.XmlParts.ContainsKey(ExcelFormulaXmlCompatibility.MetadataPartPath))
        {
            ExcelFormulaXmlCompatibility.EnsureDynamicArrayMetadataPart(_package);
        }
        InvalidateCalcChain();
        return this;
    }

    /// <summary>Performs the rename sheet operation.</summary>
    public WorkbookTemplateEditor RenameSheet(string oldName, string newName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(oldName);
        ArgumentException.ThrowIfNullOrWhiteSpace(newName);

        XDocument wbDoc = _package.GetRequiredXml(MainPartPath);
        List<XElement> sheets = wbDoc.Descendants(S + "sheet").ToList();
        XElement target = FindSheetElement(sheets, oldName)
            ?? throw new KeyNotFoundException($"Worksheet '{oldName}' was not found in workbook.");

        string actualOldName = (string?)target.Attribute("name") ?? oldName;
        var otherNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (XElement sh in sheets)
        {
            if (!ReferenceEquals(sh, target) && (string?)sh.Attribute("name") is { Length: > 0 } existing)
                otherNames.Add(existing);
        }

        string sanitizedNewName = SpreadsheetReferenceHelper.SanitizeSheetName(newName, otherNames, 1);
        target.SetAttributeValue("name", sanitizedNewName);

        if (!string.Equals(actualOldName, sanitizedNewName, StringComparison.OrdinalIgnoreCase))
        {
            bool anyUpdated = false;
            foreach (XDocument wsDoc in GetWorksheetDocuments())
            {
                foreach (XElement fEl in wsDoc.Descendants(S + "f"))
                {
                    if (string.IsNullOrWhiteSpace(fEl.Value)) continue;
                    string updated = A1FormulaReferenceRewriter.RenameSheet(fEl.Value, actualOldName, sanitizedNewName);
                    if (!string.Equals(updated, fEl.Value, StringComparison.Ordinal))
                    {
                        fEl.Value = updated;
                        fEl.Parent?.Element(S + "v")?.Remove();
                        anyUpdated = true;
                    }
                }

                foreach (XElement cfFormula in wsDoc.Descendants(S + "cfRule").Elements(S + "formula"))
                {
                    if (string.IsNullOrWhiteSpace(cfFormula.Value)) continue;
                    string updated = A1FormulaReferenceRewriter.RenameSheet(cfFormula.Value, actualOldName, sanitizedNewName);
                    if (!string.Equals(updated, cfFormula.Value, StringComparison.Ordinal))
                    {
                        cfFormula.Value = updated;
                        anyUpdated = true;
                    }
                }

                foreach (XElement dv in wsDoc.Descendants(S + "dataValidation"))
                {
                    anyUpdated |= RewriteDataValidationSheetRefs(dv, actualOldName, sanitizedNewName);
                }

                foreach (XElement hl in wsDoc.Descendants(S + "hyperlink"))
                {
                    if ((string?)hl.Attribute("location") is not { Length: > 0 } loc) continue;
                    string updatedLoc = A1FormulaReferenceRewriter.RewriteHyperlinkLocation(loc, actualOldName, sanitizedNewName);
                    if (!string.Equals(updatedLoc, loc, StringComparison.Ordinal))
                    {
                        hl.SetAttributeValue("location", updatedLoc);
                    }
                }
            }

            if (wbDoc.Root?.Element(S + "definedNames") is { } definedNames)
            {
                foreach (XElement dn in definedNames.Elements(S + "definedName"))
                {
                    if (string.IsNullOrWhiteSpace(dn.Value)) continue;
                    string updated = A1FormulaReferenceRewriter.RenameSheet(dn.Value, actualOldName, sanitizedNewName);
                    if (!string.Equals(updated, dn.Value, StringComparison.Ordinal))
                    {
                        dn.Value = updated;
                        anyUpdated = true;
                    }
                }
            }

            foreach (KeyValuePair<string, XDocument> kvp in _package.XmlParts)
            {
                if (kvp.Key.StartsWith("xl/charts/", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (XElement cf in kvp.Value.Descendants(C + "f"))
                    {
                        if (string.IsNullOrWhiteSpace(cf.Value)) continue;
                        string updated = A1FormulaReferenceRewriter.RenameSheet(cf.Value, actualOldName, sanitizedNewName);
                        if (!string.Equals(updated, cf.Value, StringComparison.Ordinal))
                        {
                            cf.Value = updated;
                            anyUpdated = true;
                        }
                    }
                }
                else if (kvp.Key.StartsWith("xl/pivotCache/", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (XElement wsSrc in kvp.Value.Descendants(S + "worksheetSource"))
                    {
                        if (string.Equals((string?)wsSrc.Attribute("sheet"), actualOldName, StringComparison.OrdinalIgnoreCase))
                        {
                            wsSrc.SetAttributeValue("sheet", sanitizedNewName);
                            anyUpdated = true;
                        }
                    }
                }
            }

            if (anyUpdated) SetFullCalcOnLoad(true);
            InvalidateCalcChain();
        }

        return this;
    }

    private static bool RewriteDataValidationSheetRefs(XElement dv, string oldSheetName, string newSheetName)
    {
        bool changed = false;
        foreach (string childName in new[] { "formula1", "formula2" })
        {
            if (dv.Element(S + childName) is not { } fEl || string.IsNullOrWhiteSpace(fEl.Value)) continue;
            string updated = A1FormulaReferenceRewriter.RenameSheet(fEl.Value, oldSheetName, newSheetName);
            if (!string.Equals(updated, fEl.Value, StringComparison.Ordinal))
            {
                fEl.Value = updated;
                changed = true;
            }
        }
        return changed;
    }

    /// <summary>Performs the delete sheet operation.</summary>
    public WorkbookTemplateEditor DeleteSheet(string sheetName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sheetName);
        XDocument wbDoc = _package.GetRequiredXml(MainPartPath);
        List<XElement> sheets = wbDoc.Descendants(S + "sheet").ToList();
        if (sheets.Count <= 1) throw new InvalidOperationException("Cannot delete the only remaining sheet in the workbook.");

        XElement target = FindSheetElement(sheets, sheetName)
            ?? throw new KeyNotFoundException($"Worksheet '{sheetName}' was not found in workbook.");

        int deletedIndex = sheets.IndexOf(target);
        string relId = (string?)target.Attribute(R + "id") ?? throw new InvalidDataException($"Worksheet '{sheetName}' is missing r:id attribute.");
        string sheetPart = ResolveSheetPartPath(relId);
        List<string> candidateSubParts = CollectInternalRelationshipTargets(sheetPart);

        target.Remove();
        _package.GetOrCreateRels(MainPartPath).Descendants().FirstOrDefault(e =>
            e.Name.LocalName == "Relationship" && string.Equals((string?)e.Attribute("Id"), relId, StringComparison.Ordinal))?.Remove();

        _package.XmlParts.Remove(sheetPart);
        _package.XmlParts.Remove(TemplatePackage.BuildRelsPath(sheetPart));
        _package.RemoveOverrideContentType(sheetPart);

        foreach (string subPart in candidateSubParts)
        {
            RemoveExclusivePartGraphIfUnreferenced(subPart);
        }

        if (wbDoc.Root?.Element(S + "definedNames") is { } definedNames)
        {
            foreach (XElement dn in definedNames.Elements(S + "definedName").ToList())
            {
                if (int.TryParse((string?)dn.Attribute("localSheetId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int localId))
                {
                    if (localId == deletedIndex) dn.Remove();
                    else if (localId > deletedIndex) dn.SetAttributeValue("localSheetId", (localId - 1).ToString(CultureInfo.InvariantCulture));
                }
            }
            if (!definedNames.HasElements) definedNames.Remove();
        }
        PruneOrphanedPivotCaches();
        InvalidateCalcChain();
        return this;
    }

    private List<string> CollectInternalRelationshipTargets(string ownerPartPath)
    {
        var targets = new List<string>();
        string relsPath = TemplatePackage.BuildRelsPath(ownerPartPath);
        if (!_package.XmlParts.TryGetValue(relsPath, out XDocument? relsDoc) || relsDoc.Root is null)
        {
            return targets;
        }

        string sourceDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(relsPath);
        foreach (XElement rel in relsDoc.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
        {
            if (string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
                continue;
            string? target = (string?)rel.Attribute("Target");
            if (!string.IsNullOrWhiteSpace(target))
            {
                targets.Add(OoxmlPackageValidator.ResolveTargetPath(sourceDir, target));
            }
        }

        return targets;
    }

    private void RemoveExclusivePartGraphIfUnreferenced(string partPath)
    {
        if (IsPartReferencedInAnyRels(partPath))
        {
            return;
        }

        List<string> childTargets = CollectInternalRelationshipTargets(partPath);
        _package.XmlParts.Remove(partPath);
        _package.BinaryParts.Remove(partPath);
        _package.XmlParts.Remove(TemplatePackage.BuildRelsPath(partPath));
        _package.RemoveOverrideContentType(partPath);

        foreach (string child in childTargets)
        {
            RemoveExclusivePartGraphIfUnreferenced(child);
        }
    }

    private bool IsPartReferencedInAnyRels(string targetPartPath)
    {
        foreach (KeyValuePair<string, XDocument> kvp in _package.XmlParts)
        {
            if (!kvp.Key.EndsWith(".rels", StringComparison.OrdinalIgnoreCase) || kvp.Value.Root is null)
                continue;
            string sourceDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(kvp.Key);
            foreach (XElement rel in kvp.Value.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
            {
                if (string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
                    continue;
                string? target = (string?)rel.Attribute("Target");
                if (!string.IsNullOrWhiteSpace(target) &&
                    string.Equals(OoxmlPackageValidator.ResolveTargetPath(sourceDir, target), targetPartPath, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Deletes a single 1-based row and shifts cells, merged regions, hyperlinks, and formulas upward.</summary>
    public WorkbookTemplateEditor DeleteRow(string sheetName, int row1Based) =>
        DeleteRow(sheetName, row1Based, count: 1, shiftFormulas: true);

    /// <summary>Performs the set sheet tab color operation.</summary>
    public WorkbookTemplateEditor SetSheetTabColor(string sheetName, string hex)
    {
        string argb = DocumentColor.NormalizeArgbHex(hex);
        XElement wsRoot = ResolveWorksheetDocument(sheetName).Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        XElement? sheetPr = wsRoot.Element(S + "sheetPr");
        if (sheetPr is null)
        {
            sheetPr = new XElement(S + "sheetPr");
            TemplateXmlHelpers.InsertElementInSchemaOrder(wsRoot, sheetPr, WorksheetChildOrder);
        }

        sheetPr.Element(S + "tabColor")?.Remove();
        TemplateXmlHelpers.InsertElementInSchemaOrder(sheetPr, new XElement(S + "tabColor", new XAttribute("rgb", argb)), SheetPrChildOrder);
        return this;
    }

    /// <summary>Performs the set sheet background image operation.</summary>
    public WorkbookTemplateEditor SetSheetBackgroundImage(string sheetName, byte[] imageBytes)
    {
        ArgumentNullException.ThrowIfNull(imageBytes);
        OoxmlImageInfo info = OoxmlImageHelper.Inspect(imageBytes);
        if (info.Format == OoxmlImageFormat.Svg)
        {
            imageBytes = OoxmlSvgFallbackRenderer.BuildSvgFallbackPng(imageBytes, info.WidthPx, info.HeightPx);
            info = OoxmlImageHelper.Inspect(imageBytes);
        }
        string sheetPart = ResolveWorksheetPartPath(sheetName);
        XElement wsRoot = _package.GetRequiredXml(sheetPart).Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");

        int mediaNum = TemplateEditingHelpers.FindNextUnusedMediaNumber(_package, "xl/media/");
        string mediaNumStr = mediaNum.ToString(CultureInfo.InvariantCulture);
        _package.BinaryParts[$"xl/media/image{mediaNumStr}.{info.Extension}"] = imageBytes;
        _package.EnsureDefaultContentType(info.Extension, info.ContentType);
        string rid = _package.AddRelationship(sheetPart, RelImage, $"../media/image{mediaNumStr}.{info.Extension}");

        wsRoot.Element(S + "picture")?.Remove();
        TemplateXmlHelpers.InsertElementInSchemaOrder(wsRoot, new XElement(S + "picture", new XAttribute(R + "id", rid)), WorksheetChildOrder);
        return this;
    }

    /// <summary>
    /// Adds an image anchored at the specified 1-based cell on <paramref name="sheetName"/>,
    /// optionally applying pure-managed RGBA blending and DrawingML visual effects.
    /// </summary>
    public WorkbookTemplateEditor AddImageToSheet(
        string sheetName,
        byte[] imageBytes,
        int fromCol1Based,
        int fromRow1Based,
        int widthPx = 0,
        int heightPx = 0,
        DocumentImageEffectOptions? effects = null)
    {
        ArgumentNullException.ThrowIfNull(imageBytes);
        ArgumentOutOfRangeException.ThrowIfLessThan(fromCol1Based, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(fromRow1Based, 1);

        string sheetPart = ResolveWorksheetPartPath(sheetName);
        XElement wsRoot = _package.GetRequiredXml(sheetPart).Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");

        OoxmlImageInfo rawInfo = OoxmlImageHelper.Inspect(imageBytes);
        int wPx = widthPx > 0 ? widthPx : rawInfo.WidthPx;
        int hPx = heightPx > 0 ? heightPx : rawInfo.HeightPx;
        DocumentImageEffectOptions? eff = effects is { HasAnyEffect: true } ? effects.ResolveEffective() : null;

        string mediaPath;
        string? svgMediaPath = null;
        bool rasterProcessed = false;

        if (rawInfo.Format == OoxmlImageFormat.Svg)
        {
            int svgNum = TemplateEditingHelpers.FindNextUnusedMediaNumber(_package, "xl/media/");
            svgMediaPath = string.Create(CultureInfo.InvariantCulture, $"xl/media/image{svgNum}.svg");
            _package.BinaryParts[svgMediaPath] = imageBytes;
            _package.EnsureDefaultContentType("svg", "image/svg+xml");

            byte[] pngBytes = OoxmlSvgFallbackRenderer.BuildSvgFallbackPng(imageBytes, wPx, hPx);
            if (eff is not null && DocumentImageEffectProcessor.IsRasterEffectProcessed(pngBytes, eff))
            {
                pngBytes = DocumentImageEffectProcessor.Apply(pngBytes, eff);
                rasterProcessed = true;
            }

            int pngNum = TemplateEditingHelpers.FindNextUnusedMediaNumber(_package, "xl/media/");
            mediaPath = string.Create(CultureInfo.InvariantCulture, $"xl/media/image{pngNum}.png");
            _package.BinaryParts[mediaPath] = pngBytes;
            _package.EnsureDefaultContentType("png", "image/png");
        }
        else
        {
            byte[] finalBytes = imageBytes;
            rasterProcessed = eff is not null && DocumentImageEffectProcessor.IsRasterEffectProcessed(finalBytes, eff);
            if (rasterProcessed)
            {
                finalBytes = DocumentImageEffectProcessor.Apply(finalBytes, eff);
            }

            OoxmlImageInfo info = OoxmlImageHelper.Inspect(finalBytes);
            int mediaNum = TemplateEditingHelpers.FindNextUnusedMediaNumber(_package, "xl/media/");
            mediaPath = string.Create(CultureInfo.InvariantCulture, $"xl/media/image{mediaNum}.{info.Extension}");
            _package.BinaryParts[mediaPath] = finalBytes;
            _package.EnsureDefaultContentType(info.Extension, info.ContentType);
        }

        XNamespace xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
        XNamespace a = "http://schemas.openxmlformats.org/drawingml/2006/main";

        string drawingPart;
        XDocument drawingDoc;
        XElement? existingDrawingRef = wsRoot.Element(S + "drawing");
        if (existingDrawingRef is not null && (string?)existingDrawingRef.Attribute(R + "id") is { Length: > 0 } drwRid)
        {
            string? drwTarget = _package.GetOrCreateRels(sheetPart).Descendants()
                .Where(e => e.Name.LocalName == "Relationship" && string.Equals((string?)e.Attribute("Id"), drwRid, StringComparison.Ordinal))
                .Select(e => (string?)e.Attribute("Target"))
                .FirstOrDefault();
            drawingPart = !string.IsNullOrEmpty(drwTarget)
                ? OoxmlPackageValidator.ResolveTargetPath("xl/worksheets", drwTarget)
                : throw new InvalidDataException($"Drawing relationship '{drwRid}' was not found.");
            drawingDoc = _package.GetRequiredXml(drawingPart);
        }
        else
        {
            int drwNum = FindNextUnusedPartNumber("xl/drawings/drawing", ".xml");
            drawingPart = string.Create(CultureInfo.InvariantCulture, $"xl/drawings/drawing{drwNum}.xml");
            drawingDoc = new XDocument(
                new XDeclaration("1.0", "utf-8", "yes"),
                new XElement(xdr + "wsDr",
                    new XAttribute(XNamespace.Xmlns + "xdr", xdr.NamespaceName),
                    new XAttribute(XNamespace.Xmlns + "a", a.NamespaceName),
                    new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName)));
            _package.XmlParts[drawingPart] = drawingDoc;
            _package.SetOverrideContentType(drawingPart, DrawingContentType);
            string newDrwRid = _package.AddRelationship(sheetPart, RelDrawing, TemplatePackage.BuildRelativeTarget("xl/worksheets", drawingPart));
            TemplateXmlHelpers.InsertElementInSchemaOrder(wsRoot, new XElement(S + "drawing", new XAttribute(R + "id", newDrwRid)), WorksheetChildOrder);
        }

        uint maxId = 0;
        foreach (XElement cNvPr in drawingDoc.Descendants().Where(e => e.Name.LocalName == "cNvPr"))
        {
            if (uint.TryParse((string?)cNvPr.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint id) && id > maxId)
            {
                maxId = id;
            }
        }

        string imgRid = _package.AddRelationship(drawingPart, RelImage, TemplatePackage.BuildRelativeTarget("xl/drawings", mediaPath));
        string? svgRid = svgMediaPath is not null
            ? _package.AddRelationship(drawingPart, RelImage, TemplatePackage.BuildRelativeTarget("xl/drawings", svgMediaPath))
            : null;
        long cx = OoxmlUnits.PixelsToEmu(wPx);
        long cy = OoxmlUnits.PixelsToEmu(hPx);
        string idStr = (maxId + 1).ToString(CultureInfo.InvariantCulture);

        drawingDoc.Root!.Add(SpreadsheetXmlWriter.BuildOneCellAnchorElement(fromCol1Based, fromRow1Based, cx, cy, idStr, imgRid, eff, rasterProcessed, svgRid));
        return this;
    }

    /// <summary>
    /// Adds an image loaded from disk anchored at the specified 1-based cell on <paramref name="sheetName"/>,
    /// optionally applying pure-managed RGBA blending and DrawingML visual effects.
    /// </summary>
    public WorkbookTemplateEditor AddImageToSheet(
        string sheetName,
        string imagePath,
        int fromCol1Based,
        int fromRow1Based,
        int widthPx = 0,
        int heightPx = 0,
        DocumentImageEffectOptions? effects = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        return AddImageToSheet(sheetName, File.ReadAllBytes(imagePath), fromCol1Based, fromRow1Based, widthPx, heightPx, effects);
    }

    /// <summary>Performs the set watermark operation.</summary>
    public WorkbookTemplateEditor SetWatermark(string sheetName, string text, Action<DocumentWatermarkOptions>? configure = null)
    {
        DocumentWatermarkOptions? wm = new WorksheetBuilder(sheetName).WithWatermark(text, configure).WatermarkOptions;
        if (wm is null || string.IsNullOrWhiteSpace(wm.Text)) return this;
        return SetHeaderFooter(sheetName, hf => hf.OddHeader = SpreadsheetVisualsXmlWriter.FormatWatermarkHeaderText(wm));
    }

    /// <summary>Performs the extract images operation.</summary>
    public IReadOnlyList<OoxmlExtractedImage> ExtractImages() => OoxmlImageExtractor.Extract(_package.ToBytes());

    /// <summary>Performs the compress images operation.</summary>
    public OoxmlImageCompressionReport CompressImages(OoxmlImageCompressionOptions? options = null) =>
        OoxmlImageCompressor.CompressPackageInPlace(_package, options);

    /// <summary>Performs the to template bytes operation.</summary>
    public byte[] ToTemplateBytes() =>
        BuildEvaluatedPackageBytes(OoxmlThemeApplierShared.XltxMainContentType);

    /// <summary>Performs the save as template operation.</summary>
    public void SaveAsTemplate(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        byte[] bytes = ToTemplateBytes();
        OoxmlThemeApplierShared.WriteBinaryFile(path, bytes);
    }

    /// <summary>Performs the save as template operation.</summary>
    public void SaveAsTemplate(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        byte[] bytes = ToTemplateBytes();
        stream.Write(bytes, 0, bytes.Length);
    }

    /// <summary>Performs the apply theme operation.</summary>
    public WorkbookTemplateEditor ApplyTheme(OoxmlTheme theme)
    {
        WorkbookThemeApplier.ApplyToWorkbook(_package, theme);
        return this;
    }

    /// <summary>Performs the apply theme operation.</summary>
    public WorkbookTemplateEditor ApplyTheme(string presetNameOrPath) =>
        ApplyTheme(OoxmlThemeApplierShared.ResolveTheme(presetNameOrPath));

    /// <summary>Performs the extract theme operation.</summary>
    public OoxmlTheme ExtractTheme() =>
        OoxmlThemeXmlCodec.ExtractThemeFromPackage(_package.ToBytes());

    private string ResolveWorksheetPartPath(string sheetName)
    {
        ArgumentException.ThrowIfNullOrEmpty(sheetName);
        XElement match = FindSheetElement(_package.GetRequiredXml(MainPartPath).Descendants(S + "sheet").ToList(), sheetName)
            ?? throw new KeyNotFoundException($"Worksheet '{sheetName}' was not found in workbook.");
        return ResolveSheetPartPath((string?)match.Attribute(R + "id")
            ?? throw new InvalidDataException($"Worksheet '{sheetName}' is missing r:id attribute."));
    }

    private string ResolveSheetPartPath(string relId)
    {
        string? target = _package.GetRequiredXml(TemplatePackage.BuildRelsPath(MainPartPath)).Descendants()
            .Where(e => e.Name.LocalName == "Relationship")
            .FirstOrDefault(e => string.Equals((string?)e.Attribute("Id"), relId, StringComparison.Ordinal))?.Attribute("Target")?.Value;
        return string.IsNullOrEmpty(target)
            ? throw new InvalidDataException($"Worksheet relationship '{relId}' was not found.")
            : OoxmlPackageValidator.ResolveTargetPath("xl", target);
    }

    private static XElement? FindSheetElement(List<XElement> sheets, string name) =>
        sheets.FirstOrDefault(e => string.Equals((string?)e.Attribute("name"), name, StringComparison.Ordinal))
        ?? sheets.FirstOrDefault(e => string.Equals((string?)e.Attribute("name"), name, StringComparison.OrdinalIgnoreCase));

    private int FindNextUnusedPartNumber(string prefix, string suffix)
    {
        int num = 1;
        while (_package.XmlParts.ContainsKey($"{prefix}{num.ToString(CultureInfo.InvariantCulture)}{suffix}")) num++;
        return num;
    }

    private (Dictionary<int, int> XfMap, Dictionary<int, int> DxfMap) MergeStylesFrom(TemplatePackage tempPkg)
    {
        var xfMap = new Dictionary<int, int>();
        var dxfMap = new Dictionary<int, int>();
        if (!tempPkg.XmlParts.TryGetValue("xl/styles.xml", out XDocument? srcStyles) || srcStyles.Root is null) return (xfMap, dxfMap);

        if (!_package.XmlParts.TryGetValue("xl/styles.xml", out XDocument? dstStyles) || dstStyles.Root is null)
        {
            _package.XmlParts["xl/styles.xml"] = new XDocument(srcStyles);
            _package.SetOverrideContentType("xl/styles.xml", StylesContentType);
            if (!_package.GetOrCreateRels(MainPartPath).Descendants().Any(e => e.Name.LocalName == "Relationship" &&
                string.Equals((string?)e.Attribute("Type"), RelStyles, StringComparison.Ordinal)))
                _package.AddRelationship(MainPartPath, RelStyles, "styles.xml");

            for (int i = 0; i < (srcStyles.Root.Element(S + "cellXfs")?.Elements(S + "xf").Count() ?? 0); i++) xfMap[i] = i;
            for (int i = 0; i < (srcStyles.Root.Element(S + "dxfs")?.Elements(S + "dxf").Count() ?? 0); i++) dxfMap[i] = i;
            return (xfMap, dxfMap);
        }

        XElement dstRoot = dstStyles.Root, srcRoot = srcStyles.Root;
        var numFmtMap = new Dictionary<int, int>();
        if (srcRoot.Element(S + "numFmts") is { HasElements: true } srcNumFmts)
        {
            XElement dstNumFmts = EnsureStylesContainer(dstRoot, "numFmts");
            int nextNfId = dstNumFmts.Elements(S + "numFmt").Select(e => ParseIntAttr(e, "numFmtId", 163)).DefaultIfEmpty(163).Max() + 1;
            nextNfId = Math.Max(164, nextNfId);
            foreach (XElement nf in srcNumFmts.Elements(S + "numFmt"))
            {
                int oldId = ParseIntAttr(nf, "numFmtId", 164);
                int newId = nextNfId++;
                numFmtMap[oldId] = newId;
                var clone = new XElement(nf);
                clone.SetAttributeValue("numFmtId", newId.ToString(CultureInfo.InvariantCulture));
                dstNumFmts.Add(clone);
            }
            dstNumFmts.SetAttributeValue("count", dstNumFmts.Elements(S + "numFmt").Count().ToString(CultureInfo.InvariantCulture));
        }

        int fontOffset = AppendStyleItems(dstRoot, srcRoot, "fonts", "font");
        int fillOffset = AppendStyleItems(dstRoot, srcRoot, "fills", "fill");
        int borderOffset = AppendStyleItems(dstRoot, srcRoot, "borders", "border");

        XElement dstXfs = EnsureStylesContainer(dstRoot, "cellXfs");
        int xfOffset = dstXfs.Elements(S + "xf").Count(), srcXfIdx = 0;
        foreach (XElement xf in srcRoot.Element(S + "cellXfs")?.Elements(S + "xf") ?? Enumerable.Empty<XElement>())
        {
            var clone = new XElement(xf);
            int nfId = ParseIntAttr(clone, "numFmtId", 0);
            if (numFmtMap.TryGetValue(nfId, out int mappedNf)) clone.SetAttributeValue("numFmtId", mappedNf.ToString(CultureInfo.InvariantCulture));
            clone.SetAttributeValue("fontId", (ParseIntAttr(clone, "fontId", 0) + fontOffset).ToString(CultureInfo.InvariantCulture));
            clone.SetAttributeValue("fillId", (ParseIntAttr(clone, "fillId", 0) + fillOffset).ToString(CultureInfo.InvariantCulture));
            clone.SetAttributeValue("borderId", (ParseIntAttr(clone, "borderId", 0) + borderOffset).ToString(CultureInfo.InvariantCulture));
            dstXfs.Add(clone);
            xfMap[srcXfIdx++] = xfOffset++;
        }
        dstXfs.SetAttributeValue("count", dstXfs.Elements(S + "xf").Count().ToString(CultureInfo.InvariantCulture));

        if (srcRoot.Element(S + "dxfs") is { HasElements: true } srcDxfs)
        {
            XElement dstDxfs = EnsureStylesContainer(dstRoot, "dxfs");
            int dxfOffset = dstDxfs.Elements(S + "dxf").Count(), srcDxfIdx = 0;
            foreach (XElement dxf in srcDxfs.Elements(S + "dxf")) { dstDxfs.Add(new XElement(dxf)); dxfMap[srcDxfIdx++] = dxfOffset++; }
            dstDxfs.SetAttributeValue("count", dstDxfs.Elements(S + "dxf").Count().ToString(CultureInfo.InvariantCulture));
        }
        return (xfMap, dxfMap);
    }

    private static int AppendStyleItems(XElement dstRoot, XElement srcRoot, string containerName, string itemName)
    {
        XElement dstContainer = EnsureStylesContainer(dstRoot, containerName);
        int offset = dstContainer.Elements(S + itemName).Count();
        foreach (XElement item in srcRoot.Element(S + containerName)?.Elements(S + itemName) ?? Enumerable.Empty<XElement>()) dstContainer.Add(new XElement(item));
        dstContainer.SetAttributeValue("count", dstContainer.Elements(S + itemName).Count().ToString(CultureInfo.InvariantCulture));
        return offset;
    }

    private static XElement EnsureStylesContainer(XElement dstRoot, string localName)
    {
        if (dstRoot.Element(S + localName) is { } el) return el;
        el = new XElement(S + localName, new XAttribute("count", "0"));
        TemplateXmlHelpers.InsertElementInSchemaOrder(dstRoot, el, StylesChildOrder);
        return el;
    }

    private static int ParseIntAttr(XElement el, string attrName, int fallback) =>
        int.TryParse((string?)el.Attribute(attrName), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;

    private void RemapSharedStringsAndStyles(XDocument newSheetDoc, TemplatePackage tempPkg, Dictionary<int, int> xfMap, Dictionary<int, int> dxfMap)
    {
        var tempItems = new List<XElement>();
        if (tempPkg.XmlParts.TryGetValue(SharedStringsPartPath, out XDocument? tempSst) && tempSst.Root is not null)
            tempItems.AddRange(tempSst.Root.Elements(S + "si"));

        foreach (XElement c in newSheetDoc.Descendants(S + "c"))
        {
            if (int.TryParse((string?)c.Attribute("s"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int oldS) && xfMap.TryGetValue(oldS, out int newS))
                c.SetAttributeValue("s", newS.ToString(CultureInfo.InvariantCulture));

            if (string.Equals((string?)c.Attribute("t"), "s", StringComparison.Ordinal) &&
                int.TryParse(c.Element(S + "v")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int sstIdx) &&
                sstIdx >= 0 && sstIdx < tempItems.Count)
            {
                c.Element(S + "v")!.Value = AddSharedStringElement(tempItems[sstIdx]).ToString(CultureInfo.InvariantCulture);
            }
        }

        foreach (XElement rule in newSheetDoc.Descendants(S + "cfRule"))
        {
            if (int.TryParse((string?)rule.Attribute("dxfId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int oldDxf) &&
                dxfMap.TryGetValue(oldDxf, out int newDxf))
                rule.SetAttributeValue("dxfId", newDxf.ToString(CultureInfo.InvariantCulture));
        }
    }

    private void CopySheetDependencies(TemplatePackage tempPkg, XDocument newSheetDoc, string newSheetPart)
    {
        if (!tempPkg.XmlParts.TryGetValue("xl/worksheets/_rels/sheet1.xml.rels", out XDocument? tempRels) || tempRels.Root is null) return;
        var ridMap = new Dictionary<string, string>(StringComparer.Ordinal);
        int maxTableId = FindMaxExistingTableIdAndNames(out HashSet<string> usedTableNames);

        foreach (XElement rel in tempRels.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
        {
            string type = (string?)rel.Attribute("Type") ?? string.Empty;
            string target = (string?)rel.Attribute("Target") ?? string.Empty;
            string oldRid = (string?)rel.Attribute("Id") ?? string.Empty;
            bool isExternal = string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase);

            string newRid;
            if (isExternal)
                newRid = _package.AddRelationship(newSheetPart, type, target, isExternal: true);
            else if (string.Equals(type, RelImage, StringComparison.Ordinal))
                newRid = _package.AddRelationship(newSheetPart, RelImage, TemplatePackage.BuildRelativeTarget("xl/worksheets", CopyMediaPart(tempPkg, OoxmlPackageValidator.ResolveTargetPath("xl/worksheets", target))));
            else if (string.Equals(type, RelDrawing, StringComparison.Ordinal))
            {
                string srcDrawing = OoxmlPackageValidator.ResolveTargetPath("xl/worksheets", target);
                int drwNum = FindNextUnusedPartNumber("xl/drawings/drawing", ".xml");
                string drwStr = drwNum.ToString(CultureInfo.InvariantCulture);
                string dstDrawing = $"xl/drawings/drawing{drwStr}.xml";
                XDocument drwDoc = new(tempPkg.GetRequiredXml(srcDrawing));
                CopyDrawingDependencies(tempPkg, srcDrawing, drwDoc, dstDrawing);
                _package.XmlParts[dstDrawing] = drwDoc;
                _package.SetOverrideContentType(dstDrawing, DrawingContentType);
                newRid = _package.AddRelationship(newSheetPart, RelDrawing, $"../drawings/drawing{drwStr}.xml");
            }
            else if (string.Equals(type, RelTable, StringComparison.Ordinal))
            {
                string srcTbl = OoxmlPackageValidator.ResolveTargetPath("xl/worksheets", target);
                int tblNum = FindNextUnusedPartNumber("xl/tables/table", ".xml");
                string tblStr = tblNum.ToString(CultureInfo.InvariantCulture);
                string dstTbl = $"xl/tables/table{tblStr}.xml";
                XDocument tblDoc = new(tempPkg.GetRequiredXml(srcTbl));
                int newTableId = ++maxTableId;
                if (tblDoc.Root is not null)
                {
                    string rawName = (string?)tblDoc.Root.Attribute("name") ?? $"Table{newTableId}";
                    string uniqueName = AllocateUniqueTableName(rawName, usedTableNames);
                    tblDoc.Root.SetAttributeValue("id", newTableId.ToString(CultureInfo.InvariantCulture));
                    tblDoc.Root.SetAttributeValue("name", uniqueName);
                    tblDoc.Root.SetAttributeValue("displayName", uniqueName);
                }

                _package.XmlParts[dstTbl] = tblDoc;
                _package.SetOverrideContentType(dstTbl, TableContentType);
                newRid = _package.AddRelationship(newSheetPart, RelTable, $"../tables/table{tblStr}.xml");
            }
            else if (string.Equals(type, RelPivotTable, StringComparison.OrdinalIgnoreCase))
                newRid = CopyPivotTableDependency(tempPkg, OoxmlPackageValidator.ResolveTargetPath("xl/worksheets", target), newSheetPart);
            else if (string.Equals(type, SpreadsheetCommentsXmlWriter.RelComments, StringComparison.OrdinalIgnoreCase))
                newRid = CopyCommentsDependency(tempPkg, OoxmlPackageValidator.ResolveTargetPath("xl/worksheets", target), newSheetPart);
            else if (string.Equals(type, SpreadsheetCommentsXmlWriter.RelVmlDrawing, StringComparison.OrdinalIgnoreCase))
                newRid = CopyVmlDependency(tempPkg, OoxmlPackageValidator.ResolveTargetPath("xl/worksheets", target), newSheetPart);
            else if (string.Equals(type, SpreadsheetCommentsXmlWriter.RelThreadedComments, StringComparison.OrdinalIgnoreCase))
                newRid = CopyThreadedCommentsDependency(tempPkg, OoxmlPackageValidator.ResolveTargetPath("xl/worksheets", target), newSheetPart);
            else continue;

            if (!string.IsNullOrEmpty(oldRid)) ridMap[oldRid] = newRid;
        }

        if (ridMap.Count > 0 && newSheetDoc.Root is not null)
        {
            RemapRidAttrsSinglePass(newSheetDoc.Root, ridMap);
        }
    }

    private void CopyDrawingDependencies(TemplatePackage tempPkg, string srcDrawing, XDocument drwDoc, string dstDrawing)
    {
        if (!tempPkg.XmlParts.TryGetValue(TemplatePackage.BuildRelsPath(srcDrawing), out XDocument? srcRels) || srcRels.Root is null) return;
        var ridMap = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (XElement rel in srcRels.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
        {
            string type = (string?)rel.Attribute("Type") ?? string.Empty;
            string target = (string?)rel.Attribute("Target") ?? string.Empty;
            string oldRid = (string?)rel.Attribute("Id") ?? string.Empty;
            string resolved = OoxmlPackageValidator.ResolveTargetPath("xl/drawings", target);

            string newRid;
            if (string.Equals(type, RelImage, StringComparison.Ordinal))
                newRid = _package.AddRelationship(dstDrawing, RelImage, TemplatePackage.BuildRelativeTarget("xl/drawings", CopyMediaPart(tempPkg, resolved)));
            else if (string.Equals(type, RelChart, StringComparison.Ordinal))
            {
                int chNum = FindNextUnusedPartNumber("xl/charts/chart", ".xml");
                string chStr = chNum.ToString(CultureInfo.InvariantCulture);
                string dstChart = $"xl/charts/chart{chStr}.xml";
                _package.XmlParts[dstChart] = new XDocument(tempPkg.GetRequiredXml(resolved));
                _package.SetOverrideContentType(dstChart, ChartContentType);
                newRid = _package.AddRelationship(dstDrawing, RelChart, $"../charts/chart{chStr}.xml");
            }
            else continue;

            if (!string.IsNullOrEmpty(oldRid)) ridMap[oldRid] = newRid;
        }

        if (ridMap.Count > 0 && drwDoc.Root is not null)
        {
            RemapRidAttrsSinglePass(drwDoc.Root, ridMap);
        }
    }

    private int FindMaxExistingTableIdAndNames(out HashSet<string> usedTableNames)
    {
        usedTableNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int maxId = 0;
        foreach (KeyValuePair<string, XDocument> kvp in _package.XmlParts)
        {
            if (!kvp.Key.StartsWith("xl/tables/table", StringComparison.OrdinalIgnoreCase) ||
                !kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                kvp.Value.Root is null)
            {
                continue;
            }

            if (int.TryParse((string?)kvp.Value.Root.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) && id > maxId)
                maxId = id;
            if ((string?)kvp.Value.Root.Attribute("name") is { Length: > 0 } name) usedTableNames.Add(name);
            if ((string?)kvp.Value.Root.Attribute("displayName") is { Length: > 0 } disp) usedTableNames.Add(disp);
        }

        return maxId;
    }

    private static string AllocateUniqueTableName(string baseName, HashSet<string> usedTableNames)
    {
        string candidate = string.IsNullOrWhiteSpace(baseName) ? "Table" : baseName.Trim();
        string unique = candidate;
        int suffix = 2;
        while (!usedTableNames.Add(unique)) unique = $"{candidate}_{suffix++}";
        return unique;
    }

    private string CopyMediaPart(TemplatePackage tempPkg, string srcMedia)
    {
        byte[] bytes = tempPkg.BinaryParts[srcMedia];
        OoxmlImageInfo info = OoxmlImageHelper.Inspect(bytes);
        int mediaNum = TemplateEditingHelpers.FindNextUnusedMediaNumber(_package, "xl/media/");
        string dstMedia = $"xl/media/image{mediaNum.ToString(CultureInfo.InvariantCulture)}.{info.Extension}";
        _package.BinaryParts[dstMedia] = bytes;
        _package.EnsureDefaultContentType(info.Extension, info.ContentType);
        return dstMedia;
    }

    private static void RemapRidAttrsSinglePass(XElement root, Dictionary<string, string> ridMap)
    {
        foreach (XElement el in root.DescendantsAndSelf())
        {
            foreach (XAttribute attr in el.Attributes())
            {
                if (attr.Name.Namespace == R && ridMap.TryGetValue(attr.Value, out string? mapped))
                {
                    attr.Value = mapped;
                }
            }
        }
    }

    private static void ShiftMergeCellsOnRowDelete(XElement wsRoot, int deletedRow)
    {
        XElement? mergeCells = wsRoot.Element(S + "mergeCells");
        if (mergeCells is null) return;
        foreach (XElement mc in mergeCells.Elements(S + "mergeCell").ToList())
        {
            if ((string?)mc.Attribute("ref") is not { Length: > 0 } mRef) continue;
            (int r1, int c1, int r2, int c2) = SpreadsheetAnalyticsHelper.ParseRangeRef(mRef);
            if (r2 < deletedRow) continue;
            if (r1 == deletedRow && r2 == deletedRow) { mc.Remove(); continue; }
            if (r1 > deletedRow) r1--;
            if (r2 >= deletedRow) r2--;
            if (r1 == r2 && c1 == c2) { mc.Remove(); continue; }
            mc.SetAttributeValue("ref", $"{SpreadsheetReferenceHelper.ToCellRef(r1, c1)}:{SpreadsheetReferenceHelper.ToCellRef(r2, c2)}");
        }
        int count = mergeCells.Elements(S + "mergeCell").Count();
        if (count == 0) mergeCells.Remove();
        else mergeCells.SetAttributeValue("count", count.ToString(CultureInfo.InvariantCulture));
    }

    private static void ShiftHyperlinksOnRowDelete(XElement wsRoot, int deletedRow)
    {
        XElement? hyperlinks = wsRoot.Element(S + "hyperlinks");
        if (hyperlinks is null) return;
        foreach (XElement hl in hyperlinks.Elements(S + "hyperlink").ToList())
        {
            if ((string?)hl.Attribute("ref") is not { Length: > 0 } cRef) continue;
            (int r, int c) = SpreadsheetReferenceHelper.ParseCellRef(cRef);
            if (r == deletedRow) hl.Remove();
            else if (r > deletedRow) hl.SetAttributeValue("ref", SpreadsheetReferenceHelper.ToCellRef(r - 1, c));
        }
        if (!hyperlinks.HasElements) hyperlinks.Remove();
    }

    private static void RecomputeWorksheetDimension(XElement wsRoot)
    {
        int minR = int.MaxValue, minC = int.MaxValue, maxR = 0, maxC = 0;
        foreach (XElement c in wsRoot.Element(S + "sheetData")?.Descendants(S + "c") ?? Enumerable.Empty<XElement>())
        {
            if ((string?)c.Attribute("r") is not { Length: > 0 } rRef) continue;
            (int r, int col) = SpreadsheetReferenceHelper.ParseCellRef(rRef);
            if (r < minR) minR = r; if (col < minC) minC = col;
            if (r > maxR) maxR = r; if (col > maxC) maxC = col;
        }
        string newRef = maxR == 0 ? "A1" : (minR == maxR && minC == maxC
            ? SpreadsheetReferenceHelper.ToCellRef(minR, minC)
            : $"{SpreadsheetReferenceHelper.ToCellRef(minR, minC)}:{SpreadsheetReferenceHelper.ToCellRef(maxR, maxC)}");
        wsRoot.Element(S + "dimension")?.SetAttributeValue("ref", newRef);
    }

    private static void UpdateWorksheetDimension(XElement wsRoot, int touchedRow, int touchedCol)
    {
        int minR = touchedRow, minC = touchedCol, maxR = touchedRow, maxC = touchedCol;
        XElement? dim = wsRoot.Element(S + "dimension");
        string? existingRef = (string?)dim?.Attribute("ref");
        if (!string.IsNullOrWhiteSpace(existingRef))
        {
            string[] parts = existingRef.Split(':', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 1)
            {
                (int r1, int c1) = SpreadsheetReferenceHelper.ParseCellRef(parts[0]);
                minR = Math.Min(minR, r1); minC = Math.Min(minC, c1);
                maxR = Math.Max(maxR, r1); maxC = Math.Max(maxC, c1);
                if (parts.Length == 2)
                {
                    (int r2, int c2) = SpreadsheetReferenceHelper.ParseCellRef(parts[1]);
                    minR = Math.Min(minR, r2); minC = Math.Min(minC, c2);
                    maxR = Math.Max(maxR, r2); maxC = Math.Max(maxC, c2);
                }
            }
        }

        string tl = SpreadsheetReferenceHelper.ToCellRef(minR, minC);
        string br = SpreadsheetReferenceHelper.ToCellRef(maxR, maxC);
        string newRef = string.Equals(tl, br, StringComparison.Ordinal) ? tl : $"{tl}:{br}";

        if (dim is null)
        {
            dim = new XElement(S + "dimension", new XAttribute("ref", newRef));
            TemplateXmlHelpers.InsertElementInSchemaOrder(wsRoot, dim, WorksheetChildOrder);
        }
        else
        {
            dim.SetAttributeValue("ref", newRef);
        }
    }
}
