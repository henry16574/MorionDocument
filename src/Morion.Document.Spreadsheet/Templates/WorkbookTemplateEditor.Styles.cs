using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Templates;

/// <summary>
/// Declarative formatting options applied to an A1 range in <see cref="WorkbookTemplateEditor.StyleRange"/>.
/// </summary>
public sealed class SpreadsheetRangeStyleOptions
{
    /// <summary>Gets or sets bold weight.</summary>
    public bool? Bold { get; set; }

    /// <summary>Gets or sets italic style.</summary>
    public bool? Italic { get; set; }

    /// <summary>Gets or sets strikethrough styling.</summary>
    public bool? Strike { get; set; }

    /// <summary>Gets or sets underline styling.</summary>
    public bool? Underline { get; set; }

    /// <summary>Gets or sets font size in points.</summary>
    public double? FontSizePt { get; set; }

    /// <summary>Gets or sets font family name.</summary>
    public string? FontName { get; set; }

    /// <summary>Gets or sets foreground text color hex (RGB or ARGB).</summary>
    public string? FontColorHex { get; set; }

    /// <summary>Gets or sets solid cell background fill color hex.</summary>
    public string? FillHex { get; set; }

    /// <summary>Gets or sets Excel number format code (for example, <c>"#,##0.00"</c> or <c>"0.0%"</c>).</summary>
    public string? NumberFormat { get; set; }

    /// <summary>Gets or sets horizontal text alignment.</summary>
    public TextAlignment? HorizontalAlignment { get; set; }

    /// <summary>Gets or sets vertical text alignment.</summary>
    public VerticalAlignment? VerticalAlignment { get; set; }

    /// <summary>Gets or sets word-wrapping behavior.</summary>
    public bool? WrapText { get; set; }

    /// <summary>Gets or sets uniform border style applied around all four cell edges.</summary>
    public SpreadsheetBorderStyle? BorderStyle { get; set; }

    /// <summary>Gets or sets uniform border color hex (defaults to dark neutral stroke when <see cref="BorderStyle"/> is set).</summary>
    public string? BorderColorHex { get; set; }

    /// <summary>Gets or sets cell protection locked state (<c>&lt;protection locked="..."/&gt;</c>).</summary>
    public bool? Locked { get; set; }

    /// <summary>Gets or sets cell protection hidden formula state (<c>&lt;protection hidden="..."/&gt;</c>).</summary>
    public bool? HiddenFormula { get; set; }
}

public sealed partial class WorkbookTemplateEditor
{
    /// <summary>Sets column width for an A1 column letter (such as <c>"C"</c>) or column range (such as <c>"B:E"</c>).</summary>
    public WorkbookTemplateEditor SetColumnWidth(string sheetName, string colLetterOrRange, double width)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(colLetterOrRange);
        double safeWidth = Math.Max(1.0, width);

        int colStart;
        int colEnd;
        string trimmed = colLetterOrRange.Trim();
        int colon = trimmed.IndexOf(':');
        if (colon >= 0)
        {
            colStart = A1Notation.ColumnNameToIndex(trimmed[..colon]);
            colEnd = A1Notation.ColumnNameToIndex(trimmed[(colon + 1)..]);
            if (colEnd < colStart) (colStart, colEnd) = (colEnd, colStart);
        }
        else
        {
            colStart = A1Notation.ColumnNameToIndex(trimmed);
            colEnd = colStart;
        }

        XElement wsRoot = ResolveWorksheetDocument(sheetName).Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        XElement cols = wsRoot.Element(S + "cols") ?? CreateColsContainer(wsRoot);

        // Split partially overlapping <col> spans and remove fully covered spans so <cols> stays non-overlapping & sorted.
        var rebuilt = new List<XElement>();
        foreach (XElement existing in cols.Elements(S + "col").ToList())
        {
            int eMin = ParseIntAttr(existing, "min", 0);
            int eMax = ParseIntAttr(existing, "max", 0);
            existing.Remove();
            if (eMin < 1 || eMax < eMin) continue;

            if (eMax < colStart || eMin > colEnd)
            {
                rebuilt.Add(existing);
                continue;
            }

            if (eMin < colStart)
            {
                var leftPart = new XElement(existing);
                leftPart.SetAttributeValue("min", eMin.ToString(CultureInfo.InvariantCulture));
                leftPart.SetAttributeValue("max", (colStart - 1).ToString(CultureInfo.InvariantCulture));
                rebuilt.Add(leftPart);
            }

            if (eMax > colEnd)
            {
                var rightPart = new XElement(existing);
                rightPart.SetAttributeValue("min", (colEnd + 1).ToString(CultureInfo.InvariantCulture));
                rightPart.SetAttributeValue("max", eMax.ToString(CultureInfo.InvariantCulture));
                rebuilt.Add(rightPart);
            }
        }

        for (int c = colStart; c <= colEnd; c++)
        {
            rebuilt.Add(new XElement(S + "col",
                new XAttribute("min", c.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("max", c.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("width", safeWidth.ToString("G6", CultureInfo.InvariantCulture)),
                new XAttribute("customWidth", "1")));
        }

        rebuilt.Sort(static (a, b) => ParseIntAttr(a, "min", 0).CompareTo(ParseIntAttr(b, "min", 0)));
        foreach (XElement colEl in rebuilt)
        {
            cols.Add(colEl);
        }

        return this;
    }

    /// <summary>
    /// Merges the specified typography, fill, border, number format, protection, and alignment deltas onto each cell's
    /// existing style inside <paramref name="a1Range"/> while deduplicating entries in <c>xl/styles.xml</c>.
    /// </summary>
    public WorkbookTemplateEditor StyleRange(string sheetName, string a1Range, SpreadsheetRangeStyleOptions style)
    {
        ArgumentNullException.ThrowIfNull(style);
        A1Range range = A1Range.Parse(a1Range);
        if (range.Kind is A1RangeKind.FullColumn or A1RangeKind.FullRow)
        {
            throw new ArgumentException("StyleRange requires a bounded cell or rectangular A1 range.", nameof(a1Range));
        }

        XDocument wsDoc = ResolveWorksheetDocument(sheetName);
        XElement wsRoot = wsDoc.Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        var mergedCache = new Dictionary<int, int>(4);

        for (int r = range.Start.Row; r <= range.End.Row; r++)
        {
            for (int c = range.Start.Column; c <= range.End.Column; c++)
            {
                XElement cell = GetOrCreateCell(wsDoc, r, c);
                int baseStyleIdx = ParseIntAttr(cell, "s", 0);
                if (!mergedCache.TryGetValue(baseStyleIdx, out int mergedXfIdx))
                {
                    mergedXfIdx = MergeAndDeduplicateCellXf(baseStyleIdx, style);
                    mergedCache[baseStyleIdx] = mergedXfIdx;
                }

                cell.SetAttributeValue("s", mergedXfIdx.ToString(CultureInfo.InvariantCulture));
            }
        }

        UpdateWorksheetDimension(wsRoot, range.End.Row, range.End.Column);
        return this;
    }

    internal void EnsureCellHasDateNumberFormat(XElement cell)
    {
        int currentStyleIdx = ParseIntAttr(cell, "s", 0);
        XDocument stylesDoc = EnsureStylesDocument();
        XElement root = stylesDoc.Root!;
        List<XElement> xfs = EnsureStylesContainer(root, "cellXfs").Elements(S + "xf").ToList();
        if ((uint)currentStyleIdx < (uint)xfs.Count)
        {
            int numFmtId = ParseIntAttr(xfs[currentStyleIdx], "numFmtId", 0);
            if (IsDateNumFmtInStyles(root, numFmtId))
            {
                return;
            }
        }

        int dateXfIdx = MergeAndDeduplicateCellXf(currentStyleIdx, new SpreadsheetRangeStyleOptions
        {
            NumberFormat = "yyyy-mm-dd"
        });
        cell.SetAttributeValue("s", dateXfIdx.ToString(CultureInfo.InvariantCulture));
    }

    private static bool IsDateNumFmtInStyles(XElement stylesRoot, int numFmtId)
    {
        if ((numFmtId >= 14 && numFmtId <= 22) || (numFmtId >= 27 && numFmtId <= 36) ||
            (numFmtId >= 45 && numFmtId <= 47) || (numFmtId >= 50 && numFmtId <= 58))
        {
            return true;
        }

        XElement? numFmts = stylesRoot.Element(S + "numFmts");
        if (numFmts is not null)
        {
            foreach (XElement nf in numFmts.Elements(S + "numFmt"))
            {
                if (ParseIntAttr(nf, "numFmtId", -1) == numFmtId)
                {
                    return ExcelStyleLookup.IsDateFormatCode((string?)nf.Attribute("formatCode"));
                }
            }
        }

        return false;
    }

    private XElement CreateColsContainer(XElement wsRoot)
    {
        var cols = new XElement(S + "cols");
        TemplateXmlHelpers.InsertElementInSchemaOrder(wsRoot, cols, WorksheetChildOrder);
        return cols;
    }

    private XDocument EnsureStylesDocument()
    {
        if (!_package.XmlParts.TryGetValue("xl/styles.xml", out XDocument? stylesDoc) || stylesDoc.Root is null)
        {
            stylesDoc = new SpreadsheetStylesRegistry("Microsoft JhengHei", 11.0).BuildStylesXml();
            _package.XmlParts["xl/styles.xml"] = stylesDoc;
            _package.SetOverrideContentType("xl/styles.xml", StylesContentType);
            if (!_package.GetOrCreateRels(MainPartPath).Descendants().Any(e =>
                e.Name.LocalName == "Relationship" && string.Equals((string?)e.Attribute("Type"), RelStyles, StringComparison.Ordinal)))
            {
                _package.AddRelationship(MainPartPath, RelStyles, "styles.xml");
            }
        }

        return stylesDoc;
    }

    private int MergeAndDeduplicateCellXf(int baseStyleIndex, SpreadsheetRangeStyleOptions delta)
    {
        XDocument stylesDoc = EnsureStylesDocument();
        XElement root = stylesDoc.Root!;
        XElement xfs = EnsureStylesContainer(root, "cellXfs");
        List<XElement> existingXfs = xfs.Elements(S + "xf").ToList();
        XElement? baseXf = (uint)baseStyleIndex < (uint)existingXfs.Count ? existingXfs[baseStyleIndex] : null;

        int baseNumFmtId = baseXf is not null ? ParseIntAttr(baseXf, "numFmtId", 0) : 0;
        int baseFontId = baseXf is not null ? ParseIntAttr(baseXf, "fontId", 0) : 0;
        int baseFillId = baseXf is not null ? ParseIntAttr(baseXf, "fillId", 0) : 0;
        int baseBorderId = baseXf is not null ? ParseIntAttr(baseXf, "borderId", 0) : 0;
        int baseXfId = baseXf is not null ? ParseIntAttr(baseXf, "xfId", 0) : 0;

        int numFmtId = !string.IsNullOrWhiteSpace(delta.NumberFormat)
            ? ResolveOrAddCustomNumFmt(root, delta.NumberFormat)
            : baseNumFmtId;

        bool hasFontDelta = delta.Bold.HasValue || delta.Italic.HasValue || delta.Strike.HasValue ||
                            delta.Underline.HasValue || delta.FontSizePt.HasValue ||
                            !string.IsNullOrWhiteSpace(delta.FontName) || !string.IsNullOrWhiteSpace(delta.FontColorHex);
        int fontId = hasFontDelta
            ? ResolveOrAddMergedFont(root, baseFontId, delta)
            : baseFontId;

        int fillId = !string.IsNullOrWhiteSpace(delta.FillHex)
            ? ResolveOrAddDeduplicatedFill(root, delta.FillHex!)
            : baseFillId;

        int borderId = delta.BorderStyle.HasValue
            ? ResolveOrAddDeduplicatedBorder(root, delta)
            : baseBorderId;

        var xe = new XElement(S + "xf",
            new XAttribute("numFmtId", numFmtId.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("fontId", fontId.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("fillId", fillId.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("borderId", borderId.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("xfId", baseXfId.ToString(CultureInfo.InvariantCulture)));

        if (numFmtId != 0) xe.Add(new XAttribute("applyNumberFormat", "1"));
        if (fontId != 0) xe.Add(new XAttribute("applyFont", "1"));
        if (fillId != 0) xe.Add(new XAttribute("applyFill", "1"));
        if (borderId != 0) xe.Add(new XAttribute("applyBorder", "1"));

        // Merge alignment onto base alignment
        XElement? baseAlign = baseXf?.Element(S + "alignment");
        bool hasAlignDelta = delta.HorizontalAlignment.HasValue || delta.VerticalAlignment.HasValue || delta.WrapText.HasValue;
        if (baseAlign is not null || hasAlignDelta)
        {
            var mergedAlign = baseAlign is not null ? new XElement(baseAlign) : new XElement(S + "alignment");
            if (delta.HorizontalAlignment.HasValue)
            {
                mergedAlign.SetAttributeValue("horizontal", delta.HorizontalAlignment.Value switch
                {
                    TextAlignment.Center => "center",
                    TextAlignment.Right => "right",
                    TextAlignment.Justify => "justify",
                    _ => "left"
                });
            }

            if (delta.VerticalAlignment.HasValue)
            {
                mergedAlign.SetAttributeValue("vertical", delta.VerticalAlignment.Value switch
                {
                    VerticalAlignment.Middle => "center",
                    VerticalAlignment.Bottom => "bottom",
                    _ => "top"
                });
            }

            if (delta.WrapText.HasValue)
            {
                if (delta.WrapText.Value) mergedAlign.SetAttributeValue("wrapText", "1");
                else mergedAlign.Attribute("wrapText")?.Remove();
            }

            if (mergedAlign.HasAttributes)
            {
                xe.Add(new XAttribute("applyAlignment", "1"));
                xe.Add(mergedAlign);
            }
        }

        // Merge protection onto base protection
        XElement? baseProt = baseXf?.Element(S + "protection");
        bool hasProtDelta = delta.Locked.HasValue || delta.HiddenFormula.HasValue;
        if (baseProt is not null || hasProtDelta)
        {
            var mergedProt = baseProt is not null ? new XElement(baseProt) : new XElement(S + "protection");
            if (delta.Locked.HasValue) mergedProt.SetAttributeValue("locked", delta.Locked.Value ? "1" : "0");
            if (delta.HiddenFormula.HasValue) mergedProt.SetAttributeValue("hidden", delta.HiddenFormula.Value ? "1" : "0");
            if (mergedProt.HasAttributes)
            {
                xe.Add(new XAttribute("applyProtection", "1"));
                xe.Add(mergedProt);
            }
        }

        return FindOrAppendDeduplicated(xfs, S + "xf", xe);
    }

    private static int ResolveOrAddCustomNumFmt(XElement root, string? numberFormat)
    {
        if (string.IsNullOrWhiteSpace(numberFormat) || string.Equals(numberFormat, "General", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        int? builtin = numberFormat switch
        {
            "0" => 1,
            "0.00" => 2,
            "#,##0" => 3,
            "#,##0.00" => 4,
            "0%" => 9,
            "0.00%" => 10,
            _ => null
        };
        if (builtin.HasValue) return builtin.Value;

        string normalized = SpreadsheetStylesRegistry.NormalizeExcelFormatCode(numberFormat);
        XElement numFmts = EnsureStylesContainer(root, "numFmts");
        foreach (XElement existing in numFmts.Elements(S + "numFmt"))
        {
            if (string.Equals((string?)existing.Attribute("formatCode"), normalized, StringComparison.Ordinal))
            {
                return ParseIntAttr(existing, "numFmtId", 164);
            }
        }

        int nextId = Math.Max(164, numFmts.Elements(S + "numFmt").Select(e => ParseIntAttr(e, "numFmtId", 163)).DefaultIfEmpty(163).Max() + 1);
        numFmts.Add(new XElement(S + "numFmt",
            new XAttribute("numFmtId", nextId.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("formatCode", normalized)));
        numFmts.SetAttributeValue("count", numFmts.Elements(S + "numFmt").Count().ToString(CultureInfo.InvariantCulture));
        return nextId;
    }

    private static int ResolveOrAddMergedFont(XElement root, int baseFontId, SpreadsheetRangeStyleOptions delta)
    {
        XElement fonts = EnsureStylesContainer(root, "fonts");
        List<XElement> existingFonts = fonts.Elements(S + "font").ToList();
        XElement? baseFont = (uint)baseFontId < (uint)existingFonts.Count ? existingFonts[baseFontId] : null;

        bool bold = delta.Bold ?? (baseFont?.Element(S + "b") is not null && !string.Equals((string?)baseFont.Element(S + "b")!.Attribute("val"), "0", StringComparison.Ordinal));
        bool italic = delta.Italic ?? (baseFont?.Element(S + "i") is not null && !string.Equals((string?)baseFont.Element(S + "i")!.Attribute("val"), "0", StringComparison.Ordinal));
        bool strike = delta.Strike ?? (baseFont?.Element(S + "strike") is not null && !string.Equals((string?)baseFont.Element(S + "strike")!.Attribute("val"), "0", StringComparison.Ordinal));
        bool underline = delta.Underline ?? (baseFont?.Element(S + "u") is not null && !string.Equals((string?)baseFont.Element(S + "u")!.Attribute("val"), "none", StringComparison.OrdinalIgnoreCase));

        double sizePt = delta.FontSizePt
            ?? (double.TryParse((string?)baseFont?.Element(S + "sz")?.Attribute("val"), NumberStyles.Float, CultureInfo.InvariantCulture, out double baseSz) ? baseSz : 11.0);
        string fontName = !string.IsNullOrWhiteSpace(delta.FontName)
            ? delta.FontName!
            : ((string?)baseFont?.Element(S + "name")?.Attribute("val") ?? "Microsoft JhengHei");

        var fe = new XElement(S + "font");
        if (bold) fe.Add(new XElement(S + "b"));
        if (italic) fe.Add(new XElement(S + "i"));
        if (strike) fe.Add(new XElement(S + "strike"));
        if (underline) fe.Add(new XElement(S + "u"));
        fe.Add(new XElement(S + "sz", new XAttribute("val", sizePt.ToString("G", CultureInfo.InvariantCulture))));

        if (!string.IsNullOrWhiteSpace(delta.FontColorHex))
        {
            fe.Add(new XElement(S + "color", new XAttribute("rgb", DocumentColor.NormalizeArgbHex(delta.FontColorHex))));
        }
        else if (baseFont?.Element(S + "color") is { } baseColor)
        {
            fe.Add(new XElement(baseColor));
        }
        else
        {
            fe.Add(new XElement(S + "color", new XAttribute("theme", "1")));
        }

        fe.Add(new XElement(S + "name", new XAttribute("val", fontName)));
        return FindOrAppendDeduplicated(fonts, S + "font", fe);
    }

    private static int ResolveOrAddDeduplicatedFill(XElement root, string fillHex)
    {
        XElement fills = EnsureStylesContainer(root, "fills");
        var candidate = new XElement(S + "fill",
            new XElement(S + "patternFill",
                new XAttribute("patternType", "solid"),
                new XElement(S + "fgColor", new XAttribute("rgb", DocumentColor.NormalizeArgbHex(fillHex))),
                new XElement(S + "bgColor", new XAttribute("indexed", "64"))));
        return FindOrAppendDeduplicated(fills, S + "fill", candidate);
    }

    private static int ResolveOrAddDeduplicatedBorder(XElement root, SpreadsheetRangeStyleOptions style)
    {
        if (!style.BorderStyle.HasValue || style.BorderStyle.Value == SpreadsheetBorderStyle.None)
        {
            return 0;
        }

        string borderName = style.BorderStyle.Value switch
        {
            SpreadsheetBorderStyle.Thin => "thin",
            SpreadsheetBorderStyle.Medium => "medium",
            SpreadsheetBorderStyle.Thick => "thick",
            SpreadsheetBorderStyle.Dashed => "dashed",
            SpreadsheetBorderStyle.Double => "double",
            _ => "thin"
        };
        string color = DocumentColor.NormalizeArgbHex(
            string.IsNullOrWhiteSpace(style.BorderColorHex) ? DocumentFluentPalette.StrokeStrong : style.BorderColorHex);
        XElement borders = EnsureStylesContainer(root, "borders");
        var candidate = new XElement(S + "border",
            BuildSide("left", borderName, color),
            BuildSide("right", borderName, color),
            BuildSide("top", borderName, color),
            BuildSide("bottom", borderName, color),
            new XElement(S + "diagonal"));
        return FindOrAppendDeduplicated(borders, S + "border", candidate);
    }

    private static int FindOrAppendDeduplicated(XElement container, XName itemName, XElement candidate)
    {
        string targetKey = candidate.ToString(SaveOptions.DisableFormatting);
        int idx = 0;
        foreach (XElement existing in container.Elements(itemName))
        {
            if (string.Equals(existing.ToString(SaveOptions.DisableFormatting), targetKey, StringComparison.Ordinal))
            {
                return idx;
            }
            idx++;
        }

        container.Add(candidate);
        container.SetAttributeValue("count", (idx + 1).ToString(CultureInfo.InvariantCulture));
        return idx;
    }

    private static XElement BuildSide(string sideName, string borderStyle, string argb) =>
        new(S + sideName,
            new XAttribute("style", borderStyle),
            new XElement(S + "color", new XAttribute("rgb", argb)));
}
