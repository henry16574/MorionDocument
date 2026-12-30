using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Word;

namespace Morion.Document.Templates;

/// <summary>
/// Non-destructive loader and editor for existing WordprocessingML (<c>.docx</c>) templates.
/// Preserves existing styles, numbering, headers/footers, drawings, and untouched OPC parts.
/// </summary>
public sealed partial class WordTemplateEditor
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XName W_body = W + "body";
    private static readonly XName W_tbl = W + "tbl";
    private static readonly XName W_tr = W + "tr";
    private static readonly XName W_tc = W + "tc";
    private static readonly XName W_p = W + "p";
    private static readonly XName W_r = W + "r";
    private static readonly XName W_t = W + "t";
    private static readonly XName W_pPr = W + "pPr";
    private static readonly XName W_rPr = W + "rPr";
    private static readonly XName W_sdt = W + "sdt";
    private static readonly XName W_sdtContent = W + "sdtContent";
    private static readonly XName W_txbxContent = W + "txbxContent";
    private static readonly XName W_drawing = W + "drawing";
    private static readonly XName W_sectPr = W + "sectPr";
    private static readonly XName W_bookmarkStart = W + "bookmarkStart";
    private static readonly XName W_bookmarkEnd = W + "bookmarkEnd";
    private static readonly XName W_id = W + "id";
    private static readonly XName W_name = W + "name";
    private static readonly XName W_type = W + "type";
    private const string MainPartPath = "word/document.xml";

    private readonly TemplatePackage _package;

    internal WordTemplateEditor(TemplatePackage package)
    {
        _package = package;
    }

    /// <summary>Performs the open operation.</summary>
    public static WordTemplateEditor Open(string path) =>
        new(TemplatePackage.Open(path, MainPartPath));

    /// <summary>Performs the open operation.</summary>
    public static WordTemplateEditor Open(byte[] bytes) =>
        new(TemplatePackage.Open(bytes, MainPartPath));

    /// <summary>Performs the open operation.</summary>
    public static WordTemplateEditor Open(Stream stream) =>
        new(TemplatePackage.Open(stream, MainPartPath));

    /// <summary>Performs the replace text operation.</summary>
    public WordTemplateEditor ReplaceText(string placeholder, string replacement)
    {
        ArgumentException.ThrowIfNullOrEmpty(placeholder);
        foreach (XDocument doc in GetTextTargetDocuments())
        {
            foreach (XElement p in doc.Descendants(W + "p"))
            {
                TemplateXmlHelpers.ReplaceTextAcrossRuns(p, W + "r", W + "t", placeholder, replacement);
            }
        }

        return this;
    }

    /// <summary>Performs the replace all operation.</summary>
    public WordTemplateEditor ReplaceAll(IReadOnlyDictionary<string, string> replacements)
    {
        ArgumentNullException.ThrowIfNull(replacements);
        if (replacements.Count == 0)
        {
            return this;
        }

        foreach (XDocument doc in GetTextTargetDocuments())
        {
            foreach (XElement p in doc.Descendants(W + "p"))
            {
                TemplateXmlHelpers.ReplaceAllAcrossRuns(p, W + "r", W + "t", replacements);
            }
        }

        return this;
    }

    /// <summary>Performs the replace image operation.</summary>
    public WordTemplateEditor ReplaceImage(string mediaTargetOrFileName, string imagePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        return ReplaceImage(mediaTargetOrFileName, File.ReadAllBytes(imagePath));
    }

    /// <summary>Performs the replace image operation.</summary>
    public WordTemplateEditor ReplaceImage(string mediaTargetOrFileName, byte[] newBytes)
    {
        _package.ReplaceMedia("word/media/", mediaTargetOrFileName, newBytes);
        return this;
    }

    /// <summary>Performs the append table rows operation.</summary>
    public WordTemplateEditor AppendTableRows(int tableIndex0Based, IEnumerable<IEnumerable<string>> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        List<XElement> tables = GetBodyElement().Descendants(W + "tbl").ToList();
        if ((uint)tableIndex0Based >= (uint)tables.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(tableIndex0Based),
                $"Table index {tableIndex0Based} is out of range (table count: {tables.Count}).");
        }

        AppendRowsToTable(tables[tableIndex0Based], rows);
        return this;
    }

    /// <summary>Performs the append table rows by header operation.</summary>
    public WordTemplateEditor AppendTableRowsByHeader(string headerContains, IEnumerable<IEnumerable<string>> rows)
    {
        ArgumentException.ThrowIfNullOrEmpty(headerContains);
        ArgumentNullException.ThrowIfNull(rows);

        foreach (XElement tbl in GetBodyElement().Descendants(W + "tbl"))
        {
            XElement? headerRow = tbl.Element(W + "tr");
            if (headerRow is null)
            {
                continue;
            }

            string headerText = string.Concat(headerRow.Descendants(W + "t").Select(t => t.Value));
            if (headerText.Contains(headerContains, StringComparison.OrdinalIgnoreCase))
            {
                AppendRowsToTable(tbl, rows);
                return this;
            }
        }

        throw new InvalidOperationException($"No table was found with a first row containing '{headerContains}'.");
    }

    /// <summary>Performs the append paragraph operation.</summary>
    public WordTemplateEditor AppendParagraph(string text) =>
        AppendParagraph(p => p.SpacingAfterPt(6).LineSpacing(1.15).AddText(text ?? string.Empty));

    /// <summary>Performs the append paragraph operation.</summary>
    public WordTemplateEditor AppendParagraph(Action<WordParagraphBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var p = new WordParagraphBuilder();
        configure(p);

        WordBuildContext ctx = CreateTemplateBuildContext(MainPartPath);
        ctx.ReserveExplicitCommentIdsFromParagraph(p);
        XElement pElem = WordXmlWriter.BuildParagraphElement(p, ctx.Document, ctx: ctx);
        WordAdvancedXmlWriter.FlushToTemplatePackage(ctx);
        XElement body = GetBodyElement();
        XElement? sectPr = body.Element(W + "sectPr");
        if (sectPr is not null)
        {
            sectPr.AddBeforeSelf(pElem);
        }
        else
        {
            body.Add(pElem);
        }

        return this;
    }

    /// <summary>Performs the remove paragraph containing operation.</summary>
    public WordTemplateEditor RemoveParagraphContaining(string marker)
    {
        ArgumentException.ThrowIfNullOrEmpty(marker);
        XElement body = GetBodyElement();
        List<XElement> paragraphs = body.Descendants(W + "p").ToList();

        foreach (XElement p in paragraphs)
        {
            string text = string.Concat(p.Descendants(W + "t").Select(t => t.Value));
            if (!text.Contains(marker, StringComparison.Ordinal))
            {
                continue;
            }

            bool hasSectPr = p.Descendants(W + "sectPr").Any();
            bool isSoleCellParagraph = p.Parent?.Name == W + "tc" && p.Parent.Elements(W + "p").Count() == 1;
            if (hasSectPr || isSoleCellParagraph)
            {
                List<XElement> removable = p.Elements().Where(e => e.Name != W + "pPr").ToList();
                foreach (XElement child in removable)
                {
                    child.Remove();
                }
            }
            else
            {
                p.Remove();
            }
        }

        return this;
    }

    /// <summary>Performs the to bytes operation.</summary>
    public byte[] ToBytes() =>
        OoxmlThemeApplierShared.BuildBytesWithMainContentType(_package, MainPartPath, OoxmlThemeApplierShared.DocxMainContentType);

    /// <summary>Performs the to template bytes operation.</summary>
    public byte[] ToTemplateBytes() =>
        OoxmlThemeApplierShared.BuildBytesWithMainContentType(_package, MainPartPath, OoxmlThemeApplierShared.DotxMainContentType);

    /// <summary>Performs the to flat opc xml operation.</summary>
    public string ToFlatOpcXml() =>
        FlatOpcXmlConverter.ToFlatOpcXml(ToBytes(), OoxmlDocumentKind.Word);

    /// <summary>Performs the save operation.</summary>
    public void Save(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        string ext = Path.GetExtension(path);
        if (string.Equals(ext, ".dotx", StringComparison.OrdinalIgnoreCase))
        {
            OoxmlThemeApplierShared.WriteBinaryFile(path, ToTemplateBytes());
            return;
        }

        if (string.Equals(ext, ".xml", StringComparison.OrdinalIgnoreCase))
        {
            OoxmlThemeApplierShared.WriteUtf8File(path, ToFlatOpcXml());
            return;
        }

        OoxmlThemeApplierShared.WriteBinaryFile(path, ToBytes());
    }

    /// <summary>Performs the save operation.</summary>
    public void Save(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        byte[] bytes = ToBytes();
        stream.Write(bytes, 0, bytes.Length);
    }

    /// <summary>Performs the save as template operation.</summary>
    public void SaveAsTemplate(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        OoxmlThemeApplierShared.WriteBinaryFile(path, ToTemplateBytes());
    }

    /// <summary>Performs the save as template operation.</summary>
    public void SaveAsTemplate(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        byte[] bytes = ToTemplateBytes();
        stream.Write(bytes, 0, bytes.Length);
    }

    /// <summary>Performs the save as flat opc xml operation.</summary>
    public void SaveAsFlatOpcXml(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        OoxmlThemeApplierShared.WriteUtf8File(path, ToFlatOpcXml());
    }

    private XElement GetBodyElement()
    {
        XDocument doc = _package.GetRequiredXml(MainPartPath);
        XElement? body = doc.Root?.Element(W + "body");
        return body ?? throw new InvalidDataException("word/document.xml is missing <w:body>.");
    }

    private IEnumerable<XDocument> GetTextTargetDocuments()
    {
        foreach (KeyValuePair<string, XDocument> kvp in _package.XmlParts)
        {
            if (string.Equals(kvp.Key, MainPartPath, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(kvp.Key, "word/footnotes.xml", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(kvp.Key, "word/endnotes.xml", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(kvp.Key, "word/comments.xml", StringComparison.OrdinalIgnoreCase) ||
                (kvp.Key.StartsWith("word/header", StringComparison.OrdinalIgnoreCase) && kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) ||
                (kvp.Key.StartsWith("word/footer", StringComparison.OrdinalIgnoreCase) && kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)))
            {
                yield return kvp.Value;
            }
        }
    }

    private static void AppendRowsToTable(XElement table, IEnumerable<IEnumerable<string>> rows)
    {
        XElement? templateRow = table.Elements(W + "tr").LastOrDefault();
        if (templateRow is null)
        {
            throw new InvalidOperationException("Target Word table has no existing rows to clone.");
        }

        List<int> gridWidths = ReadTableGridWidths(table);
        foreach (IEnumerable<string> rowValues in rows)
        {
            var clonedRow = new XElement(templateRow);
            clonedRow.Element(W + "trPr")?.Element(W + "tblHeader")?.Remove();
            clonedRow.Descendants(W + "bookmarkStart").Remove();
            clonedRow.Descendants(W + "bookmarkEnd").Remove();

            string[] values = rowValues?.ToArray() ?? Array.Empty<string>();
            ExpandCellsForValues(table, clonedRow, values.Length, gridWidths);

            List<XElement> cells = clonedRow.Elements(W + "tc").ToList();
            for (int c = 0; c < cells.Count; c++)
            {
                XElement cell = cells[c];
                cell.Element(W + "tcPr")?.Element(W + "vMerge")?.Remove();

                string cellText = c < values.Length ? (values[c] ?? string.Empty) : string.Empty;
                PopulateCellFirstParagraph(cell, cellText);
            }

            table.Add(clonedRow);
        }
    }

    private static List<int> ReadTableGridWidths(XElement table)
    {
        var widths = new List<int>();
        XElement? tblGrid = table.Element(W + "tblGrid");
        if (tblGrid is null) return widths;

        foreach (XElement gc in tblGrid.Elements(W + "gridCol"))
        {
            if (int.TryParse((string?)gc.Attribute(W + "w"), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int w) && w > 0)
            {
                widths.Add(w);
            }
        }

        return widths;
    }

    private static void ExpandCellsForValues(XElement table, XElement clonedRow, int targetValueCount, List<int> gridWidths)
    {
        List<XElement> cells = clonedRow.Elements(W + "tc").ToList();
        if (cells.Count >= targetValueCount || cells.Count == 0)
        {
            return;
        }

        // First expand any horizontally merged cells (w:gridSpan > 1) so values are not silently dropped.
        int logicalCol = 0;
        for (int i = 0; i < cells.Count && clonedRow.Elements(W + "tc").Count() < targetValueCount; i++)
        {
            XElement cell = cells[i];
            XElement? tcPr = cell.Element(W + "tcPr");
            XElement? gridSpanEl = tcPr?.Element(W + "gridSpan");
            if (gridSpanEl is null ||
                !int.TryParse((string?)gridSpanEl.Attribute(W + "val"), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int span) ||
                span <= 1)
            {
                logicalCol++;
                continue;
            }

            int neededExtra = targetValueCount - clonedRow.Elements(W + "tc").Count();
            int splitsToCreate = Math.Min(span - 1, neededExtra);
            int remainingSpan = span - splitsToCreate;
            if (remainingSpan <= 1)
            {
                gridSpanEl.Remove();
            }
            else
            {
                gridSpanEl.SetAttributeValue(W + "val", remainingSpan.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            int totalCellWidth = 0;
            XElement? tcW = tcPr?.Element(W + "tcW");
            if (tcW is not null &&
                !string.Equals((string?)tcW.Attribute(W + "type"), "pct", StringComparison.OrdinalIgnoreCase))
            {
                int.TryParse((string?)tcW.Attribute(W + "w"), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out totalCellWidth);
            }

            int fallbackEach = totalCellWidth > 0 ? Math.Max(240, totalCellWidth / span) : 1440;
            if (tcW is not null)
            {
                int firstW = SumGridWidthOrFallback(gridWidths, logicalCol, remainingSpan, fallbackEach * remainingSpan);
                tcW.SetAttributeValue(W + "w", firstW.ToString(System.Globalization.CultureInfo.InvariantCulture));
                tcW.SetAttributeValue(W + "type", "dxa");
            }

            XElement insertAnchor = cell;
            for (int k = 0; k < splitsToCreate; k++)
            {
                var splitCell = new XElement(cell);
                XElement? splitTcPr = splitCell.Element(W + "tcPr");
                splitTcPr?.Element(W + "gridSpan")?.Remove();
                splitTcPr?.Element(W + "vMerge")?.Remove();
                XElement? splitW = splitTcPr?.Element(W + "tcW");
                if (splitW is not null)
                {
                    int colW = SumGridWidthOrFallback(gridWidths, logicalCol + remainingSpan + k, 1, fallbackEach);
                    splitW.SetAttributeValue(W + "w", colW.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    splitW.SetAttributeValue(W + "type", "dxa");
                }

                insertAnchor.AddAfterSelf(splitCell);
                insertAnchor = splitCell;
            }

            logicalCol += span;
        }

        // If values still exceed logical grid columns, append matching cells and keep tblGrid synchronized.
        XElement? lastCell = clonedRow.Elements(W + "tc").LastOrDefault();
        XElement? tblGrid = table.Element(W + "tblGrid");
        while (lastCell is not null && clonedRow.Elements(W + "tc").Count() < targetValueCount)
        {
            var extraCell = new XElement(lastCell);
            extraCell.Element(W + "tcPr")?.Element(W + "gridSpan")?.Remove();
            extraCell.Element(W + "tcPr")?.Element(W + "vMerge")?.Remove();
            clonedRow.Add(extraCell);

            if (tblGrid is not null && gridWidths.Count < clonedRow.Elements(W + "tc").Count())
            {
                int newColW = gridWidths.Count > 0 ? gridWidths[^1] : 1440;
                gridWidths.Add(newColW);
                tblGrid.Add(new XElement(W + "gridCol", new XAttribute(W + "w", newColW.ToString(System.Globalization.CultureInfo.InvariantCulture))));
            }
        }
    }

    private static int SumGridWidthOrFallback(List<int> gridWidths, int startCol, int span, int fallback)
    {
        if (startCol + span <= gridWidths.Count)
        {
            int sum = 0;
            for (int i = 0; i < span; i++)
            {
                sum += gridWidths[startCol + i];
            }

            if (sum > 0) return sum;
        }

        return Math.Max(240, fallback);
    }

    private static void PopulateCellFirstParagraph(XElement cell, string text)
    {
        List<XElement> extraParagraphs = cell.Elements(W + "p").Skip(1).ToList();
        foreach (XElement extra in extraParagraphs)
        {
            extra.Remove();
        }

        XElement? p = cell.Element(W + "p");
        if (p is null)
        {
            p = new XElement(W + "p");
            cell.Add(p);
        }

        // Preserve <w:hyperlink> wrapper and first run formatting if the template cell is a hyperlink paragraph.
        XElement? firstHyperlink = p.Element(W + "hyperlink");
        if (firstHyperlink is not null)
        {
            XElement? linkRun = firstHyperlink.Element(W + "r");
            XElement? linkRPr = linkRun?.Element(W + "rPr");
            List<XElement> extraLinkChildren = firstHyperlink.Elements().Where(e => e != linkRun).ToList();
            foreach (XElement extra in extraLinkChildren) extra.Remove();

            if (linkRun is null)
            {
                linkRun = new XElement(W + "r");
                firstHyperlink.Add(linkRun);
            }
            else
            {
                List<XElement> nonRPr = linkRun.Elements().Where(e => e.Name != W + "rPr").ToList();
                foreach (XElement c in nonRPr) c.Remove();
                if (linkRPr is not null && linkRun.Element(W + "rPr") is null)
                {
                    linkRun.AddFirst(new XElement(linkRPr));
                }
            }

            var linkT = new XElement(W + "t");
            TemplateXmlHelpers.SetTextPreservingWhitespace(linkT, text);
            linkRun.Add(linkT);

            foreach (XElement sibling in p.Elements().Where(e => e.Name != W + "pPr" && e != firstHyperlink).ToList())
            {
                if (sibling.Name == W + "r" && sibling.Descendants(W + "drawing").Any()) continue;
                sibling.Remove();
            }

            return;
        }

        XElement? firstTextRun = p.Elements(W + "r").FirstOrDefault(r => !r.Descendants(W + "drawing").Any());
        XElement? templateRPr = firstTextRun?.Element(W + "rPr");
        foreach (XElement sibling in p.Elements().Where(e => e.Name != W + "pPr" && e != firstTextRun).ToList())
        {
            if (sibling.Name == W + "r" && sibling.Descendants(W + "drawing").Any()) continue;
            sibling.Remove();
        }

        if (firstTextRun is null)
        {
            firstTextRun = new XElement(W + "r");
            if (templateRPr is not null) firstTextRun.Add(new XElement(templateRPr));
            p.Add(firstTextRun);
        }
        else
        {
            foreach (XElement c in firstTextRun.Elements().Where(e => e.Name != W + "rPr").ToList())
            {
                c.Remove();
            }
        }

        var t = new XElement(W + "t");
        TemplateXmlHelpers.SetTextPreservingWhitespace(t, text);
        firstTextRun.Add(t);
    }
}
