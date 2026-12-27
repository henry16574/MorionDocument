using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace Morion.Document.Spreadsheet;

public sealed partial class StreamingWorkbookWriter
{
    private void WriteObjectCell(StreamingSheetUtf8Writer w, int rowNum, int colNum, object value, string? styleAttr = null)
    {
        switch (value)
        {
            case StreamingCellValue scv:
                if (scv.Kind != StreamingCellValueKind.Empty) WriteTypedCell(w, rowNum, colNum, scv, styleAttr);
                break;
            case string s: WriteInlineStringCell(w, rowNum, colNum, s, styleAttr); break;
            case bool b: WriteBoolCell(w, rowNum, colNum, b, styleAttr); break;
            case int i32: WriteInt64Cell(w, rowNum, colNum, i32, styleAttr); break;
            case long i64: WriteInt64Cell(w, rowNum, colNum, i64, styleAttr); break;
            case byte or sbyte or short or ushort or uint:
                WriteInt64Cell(w, rowNum, colNum, Convert.ToInt64(value, CultureInfo.InvariantCulture), styleAttr);
                break;
            case ulong u64: WriteDecimalCell(w, rowNum, colNum, (decimal)u64, styleAttr); break;
            case double d: WriteDoubleCell(w, rowNum, colNum, d, styleAttr); break;
            case float f: WriteDoubleCell(w, rowNum, colNum, f, styleAttr); break;
            case decimal dec: WriteDecimalCell(w, rowNum, colNum, dec, styleAttr); break;
            case DateTime dt: WriteDateCell(w, rowNum, colNum, dt, styleAttr); break;
            case DateTimeOffset dto: WriteDateCell(w, rowNum, colNum, dto.UtcDateTime, styleAttr); break;
            case DateOnly dateOnly: WriteDateCell(w, rowNum, colNum, dateOnly.ToDateTime(TimeOnly.MinValue), styleAttr); break;
            default: WriteInlineStringCell(w, rowNum, colNum, value.ToString() ?? string.Empty, styleAttr); break;
        }
    }

    private void WriteTypedCell(StreamingSheetUtf8Writer w, int rowNum, int colNum, StreamingCellValue value, string? styleAttr = null)
    {
        switch (value.Kind)
        {
            case StreamingCellValueKind.Text: WriteInlineStringCell(w, rowNum, colNum, value.StringValue ?? string.Empty, styleAttr); break;
            case StreamingCellValueKind.Int64: WriteInt64Cell(w, rowNum, colNum, value.Int64Value, styleAttr); break;
            case StreamingCellValueKind.Double: WriteDoubleCell(w, rowNum, colNum, value.DoubleValue, styleAttr); break;
            case StreamingCellValueKind.Decimal: WriteDecimalCell(w, rowNum, colNum, value.DecimalValue, styleAttr); break;
            case StreamingCellValueKind.Boolean: WriteBoolCell(w, rowNum, colNum, value.BoolValue, styleAttr); break;
            case StreamingCellValueKind.Date: WriteDateCell(w, rowNum, colNum, value.DateValue, styleAttr); break;
            case StreamingCellValueKind.Formula:
                string rawFormula = SanitizeFast(value.StringValue ?? "0");
                string xmlFormula = ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes(rawFormula);
                bool isDyn = ExcelFormulaXmlCompatibility.IsDynamicArrayFormula(rawFormula);
                w.WriteRaw("<c r=\""u8);
                w.WriteCellRef(rowNum, colNum);
                w.WriteByte((byte)'"');
                if (styleAttr is not null)
                {
                    w.WriteRaw(" s=\""u8);
                    w.WriteXmlAttrSanitized(styleAttr);
                    w.WriteByte((byte)'"');
                }

                if (isDyn)
                {
                    w.WriteRaw(" cm=\"1\""u8);
                    _hasDynamicArrayFormulas = true;
                }

                w.WriteRaw("><f>"u8);
                w.WriteXmlTextSanitized(xmlFormula);
                w.WriteRaw("</f></c>"u8);
                break;
        }
    }

    private static void WriteInlineStringCell(StreamingSheetUtf8Writer w, int rowNum, int colNum, string text, string? styleAttr)
    {
        string clean = SanitizeFast(text);
        w.WriteRaw("<c r=\""u8);
        w.WriteCellRef(rowNum, colNum);
        if (styleAttr is not null)
        {
            w.WriteRaw("\" s=\""u8);
            w.WriteXmlAttrSanitized(styleAttr);
        }

        if (clean.Length > 0 && (char.IsWhiteSpace(clean[0]) || char.IsWhiteSpace(clean[^1])))
        {
            w.WriteRaw("\" t=\"inlineStr\"><is><t xml:space=\"preserve\">"u8);
        }
        else
        {
            w.WriteRaw("\" t=\"inlineStr\"><is><t>"u8);
        }

        w.WriteXmlTextSanitized(clean);
        w.WriteRaw("</t></is></c>"u8);
    }

    private static void WriteInt64Cell(StreamingSheetUtf8Writer w, int rowNum, int colNum, long value, string? styleAttr)
    {
        w.WriteRaw("<c r=\""u8);
        w.WriteCellRef(rowNum, colNum);
        if (styleAttr is not null)
        {
            w.WriteRaw("\" s=\""u8);
            w.WriteXmlAttrSanitized(styleAttr);
        }

        w.WriteRaw("\"><v>"u8);
        w.WriteInt64(value);
        w.WriteRaw("</v></c>"u8);
    }

    private static void WriteDecimalCell(StreamingSheetUtf8Writer w, int rowNum, int colNum, decimal value, string? styleAttr)
    {
        w.WriteRaw("<c r=\""u8);
        w.WriteCellRef(rowNum, colNum);
        if (styleAttr is not null)
        {
            w.WriteRaw("\" s=\""u8);
            w.WriteXmlAttrSanitized(styleAttr);
        }

        w.WriteRaw("\"><v>"u8);
        w.WriteDecimalG(value);
        w.WriteRaw("</v></c>"u8);
    }

    private static void WriteDoubleCell(StreamingSheetUtf8Writer w, int rowNum, int colNum, double value, string? styleAttr = null)
    {
        w.WriteRaw("<c r=\""u8);
        w.WriteCellRef(rowNum, colNum);
        if (styleAttr is not null)
        {
            w.WriteRaw("\" s=\""u8);
            w.WriteXmlAttrSanitized(styleAttr);
        }

        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            w.WriteRaw("\" t=\"e\"><v>#NUM!</v></c>"u8);
            return;
        }

        w.WriteRaw("\"><v>"u8);
        w.WriteDouble(value, "G17");
        w.WriteRaw("</v></c>"u8);
    }

    private static void WriteBoolCell(StreamingSheetUtf8Writer w, int rowNum, int colNum, bool value, string? styleAttr = null)
    {
        w.WriteRaw("<c r=\""u8);
        w.WriteCellRef(rowNum, colNum);
        if (styleAttr is not null)
        {
            w.WriteRaw("\" s=\""u8);
            w.WriteXmlAttrSanitized(styleAttr);
        }

        w.WriteRaw(value ? "\" t=\"b\"><v>1</v></c>"u8 : "\" t=\"b\"><v>0</v></c>"u8);
    }

    private static void WriteDateCell(StreamingSheetUtf8Writer w, int rowNum, int colNum, DateTime value, string? styleAttr = null) =>
        WriteDoubleCell(w, rowNum, colNum, ExcelDateHelper.ToExcelSerial(value), styleAttr ?? "2");

    private void CloseActiveSheet()
    {
        if (_activeSheetWriter is not null)
        {
            _activeSheetWriter.WriteRaw("</sheetData>"u8);
            WriteTrailingSheetElements(_activeSheetWriter);
            _activeSheetWriter.WriteRaw("</worksheet>"u8);
            _activeSheetWriter.Dispose();
            _activeSheetWriter = null;
        }

        if (_activeSheetStream is not null)
        {
            _activeSheetStream.Dispose();
            _activeSheetStream = null;
        }

        _activeSheetOptions = null;
    }

    private void WriteXmlEntry(string entryPath, Action<XmlWriter> writeAction)
    {
        ZipArchiveEntry entry = _archive.CreateEntry(entryPath, CompressionLevel.Optimal);
        entry.LastWriteTime = _entryTimestamp;
        using Stream stream = entry.Open();
        using var writer = XmlWriter.Create(stream, _xmlSettings);
        writer.WriteStartDocument(standalone: true);
        writeAction(writer);
        writer.WriteEndDocument();
    }

    private void WriteStylesPart()
    {
        string dateFmt = SpreadsheetStylesRegistry.NormalizeExcelFormatCode(
            string.IsNullOrWhiteSpace(_options.DateFormatCode) ? "yyyy-mm-dd" : _options.DateFormatCode);
        string fontName = SanitizeFast(string.IsNullOrWhiteSpace(_options.DefaultFontName) ? "Calibri" : _options.DefaultFontName);
        string fontSize = _options.DefaultFontSizePt.ToString("G", CultureInfo.InvariantCulture);
        string headerFillArgb = DocumentColor.NormalizeArgbHex(_options.HeaderFillHex, "FF0F6CBD");
        string headerFontArgb = DocumentColor.NormalizeArgbHex(_options.HeaderFontColorHex, "FFFFFFFF");
        string borderArgb = DocumentColor.NormalizeArgbHex(DocumentFluentPalette.StrokeStrong, "FFD1D1D1");

        if (_customStyles is { Count: > 0 })
        {
            WriteStylesPartWithCustomStyles(dateFmt, fontName, _options.DefaultFontSizePt, headerFillArgb, headerFontArgb, borderArgb);
            return;
        }

        WriteXmlEntry("xl/styles.xml", w =>
        {
            w.WriteStartElement("styleSheet", NsSpreadsheet);

            w.WriteStartElement("numFmts", NsSpreadsheet);
            w.WriteAttributeString("count", "1");
            w.WriteStartElement("numFmt", NsSpreadsheet);
            w.WriteAttributeString("numFmtId", "164");
            w.WriteAttributeString("formatCode", dateFmt);
            w.WriteEndElement();
            w.WriteEndElement();

            w.WriteStartElement("fonts", NsSpreadsheet);
            w.WriteAttributeString("count", "2");
            w.WriteStartElement("font", NsSpreadsheet);
            w.WriteStartElement("sz", NsSpreadsheet); w.WriteAttributeString("val", fontSize); w.WriteEndElement();
            w.WriteStartElement("color", NsSpreadsheet); w.WriteAttributeString("theme", "1"); w.WriteEndElement();
            w.WriteStartElement("name", NsSpreadsheet); w.WriteAttributeString("val", fontName); w.WriteEndElement();
            w.WriteEndElement();
            w.WriteStartElement("font", NsSpreadsheet);
            w.WriteStartElement("b", NsSpreadsheet); w.WriteEndElement();
            w.WriteStartElement("sz", NsSpreadsheet); w.WriteAttributeString("val", fontSize); w.WriteEndElement();
            w.WriteStartElement("color", NsSpreadsheet); w.WriteAttributeString("rgb", headerFontArgb); w.WriteEndElement();
            w.WriteStartElement("name", NsSpreadsheet); w.WriteAttributeString("val", fontName); w.WriteEndElement();
            w.WriteEndElement();
            w.WriteEndElement();

            w.WriteStartElement("fills", NsSpreadsheet);
            w.WriteAttributeString("count", "3");
            w.WriteStartElement("fill", NsSpreadsheet); w.WriteStartElement("patternFill", NsSpreadsheet); w.WriteAttributeString("patternType", "none"); w.WriteEndElement(); w.WriteEndElement();
            w.WriteStartElement("fill", NsSpreadsheet); w.WriteStartElement("patternFill", NsSpreadsheet); w.WriteAttributeString("patternType", "gray125"); w.WriteEndElement(); w.WriteEndElement();
            w.WriteStartElement("fill", NsSpreadsheet);
            w.WriteStartElement("patternFill", NsSpreadsheet);
            w.WriteAttributeString("patternType", "solid");
            w.WriteStartElement("fgColor", NsSpreadsheet); w.WriteAttributeString("rgb", headerFillArgb); w.WriteEndElement();
            w.WriteStartElement("bgColor", NsSpreadsheet); w.WriteAttributeString("indexed", "64"); w.WriteEndElement();
            w.WriteEndElement();
            w.WriteEndElement();
            w.WriteEndElement();

            w.WriteStartElement("borders", NsSpreadsheet);
            w.WriteAttributeString("count", "2");
            WriteEmptyBorder(w, bottomColorArgb: null);
            WriteEmptyBorder(w, bottomColorArgb: borderArgb);
            w.WriteEndElement();

            w.WriteStartElement("cellStyleXfs", NsSpreadsheet);
            w.WriteAttributeString("count", "1");
            WriteXf(w, "0", "0", "0", "0", includeXfId: false, applyNumFmt: false, applyFont: false, applyFill: false, applyBorder: false);
            w.WriteEndElement();

            w.WriteStartElement("cellXfs", NsSpreadsheet);
            w.WriteAttributeString("count", "3");
            WriteXf(w, "0", "0", "0", "0", includeXfId: true, applyNumFmt: false, applyFont: false, applyFill: false, applyBorder: false);
            WriteXf(w, "0", "1", "2", "1", includeXfId: true, applyNumFmt: false, applyFont: true, applyFill: true, applyBorder: true);
            WriteXf(w, "164", "0", "0", "0", includeXfId: true, applyNumFmt: true, applyFont: false, applyFill: false, applyBorder: false);
            w.WriteEndElement();

            w.WriteStartElement("cellStyles", NsSpreadsheet);
            w.WriteAttributeString("count", "1");
            w.WriteStartElement("cellStyle", NsSpreadsheet);
            w.WriteAttributeString("name", "Normal");
            w.WriteAttributeString("xfId", "0");
            w.WriteAttributeString("builtinId", "0");
            w.WriteEndElement();
            w.WriteEndElement();

            w.WriteStartElement("dxfs", NsSpreadsheet); w.WriteAttributeString("count", "0"); w.WriteEndElement();
            w.WriteStartElement("tableStyles", NsSpreadsheet);
            w.WriteAttributeString("count", "0");
            w.WriteAttributeString("defaultTableStyle", "TableStyleMedium2");
            w.WriteAttributeString("defaultPivotStyle", "PivotStyleLight16");
            w.WriteEndElement();

            w.WriteEndElement();
        });
    }

    private static void WriteEmptyBorder(XmlWriter w, string? bottomColorArgb)
    {
        w.WriteStartElement("border", NsSpreadsheet);
        w.WriteStartElement("left", NsSpreadsheet); w.WriteEndElement();
        w.WriteStartElement("right", NsSpreadsheet); w.WriteEndElement();
        w.WriteStartElement("top", NsSpreadsheet); w.WriteEndElement();
        w.WriteStartElement("bottom", NsSpreadsheet);
        if (bottomColorArgb is not null)
        {
            w.WriteAttributeString("style", "thin");
            w.WriteStartElement("color", NsSpreadsheet);
            w.WriteAttributeString("rgb", bottomColorArgb);
            w.WriteEndElement();
        }
        w.WriteEndElement();
        w.WriteStartElement("diagonal", NsSpreadsheet); w.WriteEndElement();
        w.WriteEndElement();
    }

    private static void WriteXf(
        XmlWriter w, string numFmtId, string fontId, string fillId, string borderId,
        bool includeXfId, bool applyNumFmt, bool applyFont, bool applyFill, bool applyBorder)
    {
        w.WriteStartElement("xf", NsSpreadsheet);
        w.WriteAttributeString("numFmtId", numFmtId);
        w.WriteAttributeString("fontId", fontId);
        w.WriteAttributeString("fillId", fillId);
        w.WriteAttributeString("borderId", borderId);
        if (includeXfId) w.WriteAttributeString("xfId", "0");
        if (applyNumFmt) w.WriteAttributeString("applyNumberFormat", "1");
        if (applyFont) w.WriteAttributeString("applyFont", "1");
        if (applyFill) w.WriteAttributeString("applyFill", "1");
        if (applyBorder) w.WriteAttributeString("applyBorder", "1");
        w.WriteEndElement();
    }

    private void WriteWorkbookPart() => WriteXmlEntry("xl/workbook.xml", w =>
    {
        w.WriteStartElement("workbook", NsSpreadsheet);
        w.WriteAttributeString("xmlns", "r", null, NsRel);

        w.WriteStartElement("bookViews", NsSpreadsheet);
        w.WriteStartElement("workbookView", NsSpreadsheet);
        w.WriteAttributeString("xWindow", "0");
        w.WriteAttributeString("yWindow", "0");
        w.WriteAttributeString("windowWidth", "19200");
        w.WriteAttributeString("windowHeight", "10800");
        w.WriteEndElement();
        w.WriteEndElement();

        w.WriteStartElement("sheets", NsSpreadsheet);
        for (int i = 0; i < _sheets.Count; i++)
        {
            (string name, int sheetIdx) = _sheets[i];
            w.WriteStartElement("sheet", NsSpreadsheet);
            w.WriteAttributeString("name", SanitizeFast(name));
            w.WriteAttributeString("sheetId", sheetIdx.ToString(CultureInfo.InvariantCulture));
            w.WriteAttributeString("id", NsRel, $"rId{sheetIdx}");
            w.WriteEndElement();
        }
        w.WriteEndElement();

        w.WriteStartElement("calcPr", NsSpreadsheet);
        w.WriteAttributeString("calcId", "191029");
        w.WriteAttributeString("fullCalcOnLoad", "1");
        w.WriteEndElement();

        w.WriteEndElement();
    });

    private void WriteWorkbookRelsPart() => WriteXmlEntry("xl/_rels/workbook.xml.rels", w =>
    {
        w.WriteStartElement("Relationships", NsPkgRel);
        for (int i = 0; i < _sheets.Count; i++)
        {
            int idx = _sheets[i].SheetIndex;
            WriteRel(w, $"rId{idx}", RelWorksheet, $"worksheets/sheet{idx}.xml");
        }
        int nextRelId = _sheets.Count + 1;
        WriteRel(w, $"rId{nextRelId++}", RelStyles, "styles.xml");
        if (_hasDynamicArrayFormulas)
        {
            WriteRel(w, $"rId{nextRelId++}", ExcelFormulaXmlCompatibility.RelSheetMetadata, "metadata.xml");
        }
        w.WriteEndElement();
    });

    private void WriteCorePropsPart() => WriteXmlEntry("docProps/core.xml", w =>
    {
        string iso = _entryTimestamp.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        w.WriteStartElement("cp", "coreProperties", NsCoreProps);
        w.WriteAttributeString("xmlns", "dc", null, NsDc);
        w.WriteAttributeString("xmlns", "dcterms", null, NsDcTerms);
        w.WriteAttributeString("xmlns", "xsi", null, NsXsi);

        if (!string.IsNullOrEmpty(_options.Title)) w.WriteElementString("dc", "title", NsDc, SanitizeFast(_options.Title));
        if (!string.IsNullOrEmpty(_options.Author))
        {
            string author = SanitizeFast(_options.Author);
            w.WriteElementString("dc", "creator", NsDc, author);
            w.WriteElementString("cp", "lastModifiedBy", NsCoreProps, author);
        }

        w.WriteStartElement("dcterms", "created", NsDcTerms);
        w.WriteAttributeString("type", NsXsi, "dcterms:W3CDTF");
        w.WriteString(iso);
        w.WriteEndElement();

        w.WriteStartElement("dcterms", "modified", NsDcTerms);
        w.WriteAttributeString("type", NsXsi, "dcterms:W3CDTF");
        w.WriteString(iso);
        w.WriteEndElement();

        w.WriteEndElement();
    });

    private void WriteAppPropsPart() => WriteXmlEntry("docProps/app.xml", w =>
    {
        w.WriteStartElement("Properties", NsExtProps);
        w.WriteAttributeString("xmlns", "vt", null, NsVt);
        w.WriteElementString("Application", NsExtProps, "Morion.Document");
        w.WriteElementString("AppVersion", NsExtProps, "1.3.0");
        w.WriteEndElement();
    });

    private void WriteRootRelsPart() => WriteXmlEntry("_rels/.rels", w =>
    {
        w.WriteStartElement("Relationships", NsPkgRel);
        WriteRel(w, "rId1", RelOfficeDoc, "xl/workbook.xml");
        WriteRel(w, "rId2", RelCoreProps, "docProps/core.xml");
        WriteRel(w, "rId3", RelExtProps, "docProps/app.xml");
        w.WriteEndElement();
    });

    private void WriteContentTypesPart() => WriteXmlEntry("[Content_Types].xml", w =>
    {
        w.WriteStartElement("Types", NsContentTypes);
        WriteDefaultCt(w, "rels", "application/vnd.openxmlformats-package.relationships+xml");
        WriteDefaultCt(w, "xml", "application/xml");
        WriteOverrideCt(
            w,
            "/xl/workbook.xml",
            _saveAsTemplate
                ? "application/vnd.openxmlformats-officedocument.spreadsheetml.template.main+xml"
                : "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml");
        WriteOverrideCt(w, "/xl/styles.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml");
        if (_hasDynamicArrayFormulas)
        {
            WriteOverrideCt(w, "/xl/metadata.xml", ExcelFormulaXmlCompatibility.MetadataContentType);
        }
        for (int i = 0; i < _sheets.Count; i++)
        {
            WriteOverrideCt(w, $"/xl/worksheets/sheet{_sheets[i].SheetIndex}.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml");
        }
        WriteOverrideCt(w, "/docProps/core.xml", "application/vnd.openxmlformats-package.core-properties+xml");
        WriteOverrideCt(w, "/docProps/app.xml", "application/vnd.openxmlformats-officedocument.extended-properties+xml");
        w.WriteEndElement();
    });

    private static void WriteRel(XmlWriter w, string id, string type, string target)
    {
        w.WriteStartElement("Relationship", NsPkgRel);
        w.WriteAttributeString("Id", id);
        w.WriteAttributeString("Type", type);
        w.WriteAttributeString("Target", target);
        w.WriteEndElement();
    }

    private static void WriteDefaultCt(XmlWriter w, string ext, string contentType)
    {
        w.WriteStartElement("Default", NsContentTypes);
        w.WriteAttributeString("Extension", ext);
        w.WriteAttributeString("ContentType", contentType);
        w.WriteEndElement();
    }

    private static void WriteOverrideCt(XmlWriter w, string partName, string contentType)
    {
        w.WriteStartElement("Override", NsContentTypes);
        w.WriteAttributeString("PartName", partName);
        w.WriteAttributeString("ContentType", contentType);
        w.WriteEndElement();
    }

    private static string SanitizeFast(string input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;
        ReadOnlySpan<char> span = input.AsSpan();
        return span.IndexOfAny(SpecialXmlChars) < 0 && span.IndexOfAnyInRange('\uD800', '\uDFFF') < 0
            ? input
            : OoxmlXmlSecurity.StripInvalidXmlChars(input);
    }

    private static SearchValues<char> BuildSpecialXmlChars()
    {
        var chars = new List<char>(40);
        for (int c = 0x00; c < 0x20; c++)
        {
            if (c is not (0x09 or 0x0A or 0x0D)) chars.Add((char)c);
        }
        chars.Add('\uFFFE');
        chars.Add('\uFFFF');
        return SearchValues.Create(chars.ToArray());
    }
}
