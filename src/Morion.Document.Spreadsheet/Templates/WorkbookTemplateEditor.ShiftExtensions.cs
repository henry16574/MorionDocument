using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Templates;

public sealed partial class WorkbookTemplateEditor
{
    private static readonly XNamespace Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";

    /// <summary>
    /// Before overwriting or clearing a cell that is the master of a shared formula (<c>&lt;f t="shared" si="k"&gt;...&lt;/f&gt;</c>),
    /// materializes all slave cells referencing the same <c>si</c> into standalone formulas so no orphan slaves remain.
    /// </summary>
    private static void MaterializeSharedFormulaSlavesIfMaster(XDocument wsDoc, XElement cell)
    {
        XElement? fEl = cell.Element(S + "f");
        if (fEl is null ||
            !string.Equals((string?)fEl.Attribute("t"), "shared", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(fEl.Value) ||
            (string?)fEl.Attribute("si") is not { Length: > 0 } siAttr)
        {
            return;
        }

        string? masterRef = (string?)cell.Attribute("r");
        if (string.IsNullOrWhiteSpace(masterRef) || !A1CellAddress.TryParse(masterRef, out A1CellAddress masterAddr))
        {
            return;
        }

        string masterFormula = fEl.Value;
        XElement? sheetData = wsDoc.Root?.Element(S + "sheetData");
        if (sheetData is null) return;

        foreach (XElement otherCell in sheetData.Descendants(S + "c"))
        {
            if (ReferenceEquals(otherCell, cell)) continue;
            XElement? otherF = otherCell.Element(S + "f");
            if (otherF is null ||
                !string.Equals((string?)otherF.Attribute("t"), "shared", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals((string?)otherF.Attribute("si"), siAttr, StringComparison.Ordinal) ||
                !string.IsNullOrWhiteSpace(otherF.Value))
            {
                continue;
            }

            string? slaveRef = (string?)otherCell.Attribute("r");
            if (string.IsNullOrWhiteSpace(slaveRef) || !A1CellAddress.TryParse(slaveRef, out A1CellAddress slaveAddr))
            {
                continue;
            }

            string translated = A1FormulaReferenceRewriter.TranslateFormula(
                masterFormula,
                slaveAddr.Row - masterAddr.Row,
                slaveAddr.Column - masterAddr.Column);
            otherF.Value = translated;
            otherF.Attribute("t")?.Remove();
            otherF.Attribute("si")?.Remove();
            otherF.Attribute("ref")?.Remove();
        }
    }

    private static void MaterializeSharedFormulasAffectedByAxisEdit(XDocument wsDoc, bool isRow, int editStart)
    {
        XElement? sheetData = wsDoc.Root?.Element(S + "sheetData");
        if (sheetData is null) return;

        foreach (XElement c in sheetData.Descendants(S + "c"))
        {
            XElement? fEl = c.Element(S + "f");
            if (fEl is null ||
                !string.Equals((string?)fEl.Attribute("t"), "shared", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(fEl.Value))
            {
                continue;
            }

            string? rAttr = (string?)c.Attribute("r");
            if (string.IsNullOrWhiteSpace(rAttr) || !A1CellAddress.TryParse(rAttr, out A1CellAddress masterAddr))
            {
                continue;
            }

            int maxCoord = isRow ? masterAddr.Row : masterAddr.Column;
            if ((string?)fEl.Attribute("ref") is { Length: > 0 } refAttr && A1Range.TryParse(refAttr, out A1Range sharedRng))
            {
                maxCoord = Math.Max(maxCoord, isRow ? sharedRng.End.Row : sharedRng.End.Column);
            }
            else if ((string?)fEl.Attribute("si") is { Length: > 0 } siAttr)
            {
                foreach (XElement other in sheetData.Descendants(S + "c"))
                {
                    XElement? otherF = other.Element(S + "f");
                    if (otherF is null ||
                        !string.Equals((string?)otherF.Attribute("t"), "shared", StringComparison.OrdinalIgnoreCase) ||
                        !string.Equals((string?)otherF.Attribute("si"), siAttr, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if ((string?)other.Attribute("r") is { Length: > 0 } oRef && A1CellAddress.TryParse(oRef, out A1CellAddress oAddr))
                    {
                        maxCoord = Math.Max(maxCoord, isRow ? oAddr.Row : oAddr.Column);
                    }
                }
            }

            if (maxCoord >= editStart)
            {
                MaterializeSharedFormulaSlavesIfMaster(wsDoc, c);
                fEl.Attribute("t")?.Remove();
                fEl.Attribute("si")?.Remove();
                fEl.Attribute("ref")?.Remove();
            }
        }
    }

    private static void ShiftArrayFormulaRefs(XElement wsRoot, bool isRow, bool isDelete, int startIndex, int count)
    {
        XElement? sheetData = wsRoot.Element(S + "sheetData");
        if (sheetData is null) return;

        foreach (XElement fEl in sheetData.Descendants(S + "f"))
        {
            if (!string.Equals((string?)fEl.Attribute("t"), "array", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if ((string?)fEl.Attribute("ref") is not { Length: > 0 } arrRef)
            {
                continue;
            }

            if (TryShiftSingleRange(arrRef, isRow, isDelete, startIndex, count, out string shifted))
            {
                if (!string.Equals(shifted, arrRef, StringComparison.Ordinal))
                {
                    fEl.SetAttributeValue("ref", shifted);
                }
            }
            else
            {
                fEl.Attribute("ref")?.Remove();
            }
        }
    }

    private static void ShiftX14SqrefElements(XElement wsRoot, bool isRow, bool isDelete, int startIndex, int count)
    {
        XNamespace xm = SpreadsheetX14XmlWriter.Xm;
        foreach (XElement sqrefEl in wsRoot.Descendants(xm + "sqref").ToList())
        {
            string raw = sqrefEl.Value;
            if (string.IsNullOrWhiteSpace(raw)) continue;

            string? shifted = ShiftSqrefString(raw, isRow, isDelete, startIndex, count);
            if (shifted is not null)
            {
                if (!string.Equals(shifted, raw, StringComparison.Ordinal))
                {
                    sqrefEl.Value = shifted;
                }
                continue;
            }

            XElement? parent = sqrefEl.Parent;
            if (parent is null)
            {
                sqrefEl.Remove();
                continue;
            }

            string parentName = parent.Name.LocalName;
            if (string.Equals(parentName, "sparkline", StringComparison.Ordinal))
            {
                XElement? sparklines = parent.Parent;
                parent.Remove();
                if (sparklines is not null && !sparklines.Elements().Any(e => e.Name.LocalName == "sparkline"))
                {
                    XElement? group = sparklines.Parent;
                    XElement? groups = group?.Parent;
                    group?.Remove();
                    if (groups is not null && !groups.Elements().Any(e => e.Name.LocalName == "sparklineGroup"))
                    {
                        RemoveEmptyExtContainer(groups);
                    }
                }
            }
            else if (string.Equals(parentName, "dataValidation", StringComparison.Ordinal))
            {
                XElement? dvs = parent.Parent;
                parent.Remove();
                if (dvs is not null)
                {
                    int remaining = dvs.Elements().Count(e => e.Name.LocalName == "dataValidation");
                    if (remaining == 0)
                    {
                        RemoveEmptyExtContainer(dvs);
                    }
                    else
                    {
                        dvs.SetAttributeValue("count", remaining.ToString(CultureInfo.InvariantCulture));
                    }
                }
            }
            else if (string.Equals(parentName, "conditionalFormatting", StringComparison.Ordinal))
            {
                XElement? cfs = parent.Parent;
                parent.Remove();
                if (cfs is not null)
                {
                    int remaining = cfs.Elements().Count(e => e.Name.LocalName == "conditionalFormatting");
                    if (remaining == 0)
                    {
                        RemoveEmptyExtContainer(cfs);
                    }
                    else if (cfs.Attribute("count") is not null)
                    {
                        cfs.SetAttributeValue("count", remaining.ToString(CultureInfo.InvariantCulture));
                    }
                }
            }
            else
            {
                sqrefEl.Remove();
            }
        }
    }

    private static void RemoveEmptyExtContainer(XElement container)
    {
        XElement? ext = container.Parent;
        container.Remove();
        if (ext is not null && string.Equals(ext.Name.LocalName, "ext", StringComparison.Ordinal) && !ext.HasElements)
        {
            XElement? extLst = ext.Parent;
            ext.Remove();
            if (extLst is not null && string.Equals(extLst.Name.LocalName, "extLst", StringComparison.Ordinal) && !extLst.HasElements)
            {
                extLst.Remove();
            }
        }
    }

    private void ShiftAuxiliaryParityElements(
        XElement wsRoot,
        string sheetPart,
        bool isRow,
        bool isDelete,
        int startIndex,
        int count)
    {
        ShiftBreaks(wsRoot, isRow ? "rowBreaks" : "colBreaks", isDelete, startIndex, count, isRow ? A1CellAddress.MaxRow : A1CellAddress.MaxColumn);
        ShiftFrozenPane(wsRoot, isRow, isDelete, startIndex, count);
        ShiftProtectedRanges(wsRoot, isRow, isDelete, startIndex, count);
        ShiftDrawingAnchors(wsRoot, sheetPart, isRow, isDelete, startIndex, count);
        ShiftLegacyAndThreadedComments(sheetPart, isRow, isDelete, startIndex, count);
    }

    private static void ShiftBreaks(XElement wsRoot, string containerLocalName, bool isDelete, int startIndex, int count, int maxLimit)
    {
        XElement? breaks = wsRoot.Element(S + containerLocalName);
        if (breaks is null) return;

        int delEnd = startIndex + count - 1;
        foreach (XElement brk in breaks.Elements(S + "brk").ToList())
        {
            int id = ParseIntAttr(brk, "id", 0);
            if (id < 1) continue;

            if (!isDelete)
            {
                if (id >= startIndex)
                {
                    int shifted = id + count;
                    if (shifted > maxLimit) brk.Remove();
                    else brk.SetAttributeValue("id", shifted.ToString(CultureInfo.InvariantCulture));
                }
            }
            else
            {
                if (id >= startIndex && id <= delEnd)
                {
                    brk.Remove();
                }
                else if (id > delEnd)
                {
                    brk.SetAttributeValue("id", (id - count).ToString(CultureInfo.InvariantCulture));
                }
            }
        }

        int total = breaks.Elements(S + "brk").Count();
        if (total == 0)
        {
            breaks.Remove();
        }
        else
        {
            breaks.SetAttributeValue("count", total.ToString(CultureInfo.InvariantCulture));
            int manualCount = breaks.Elements(S + "brk").Count(b => string.Equals((string?)b.Attribute("man"), "1", StringComparison.Ordinal));
            breaks.SetAttributeValue("manualBreakCount", manualCount.ToString(CultureInfo.InvariantCulture));
        }
    }

    private static void ShiftFrozenPane(XElement wsRoot, bool isRow, bool isDelete, int startIndex, int count)
    {
        XElement? sheetView = wsRoot.Element(S + "sheetViews")?.Element(S + "sheetView");
        XElement? pane = sheetView?.Element(S + "pane");
        if (sheetView is null || pane is null) return;
        if (!string.Equals((string?)pane.Attribute("state"), "frozen", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        int xSplit = ParseIntAttr(pane, "xSplit", 0);
        int ySplit = ParseIntAttr(pane, "ySplit", 0);
        int axisVal = isRow ? ySplit : xSplit;
        if (axisVal <= 0) return;

        int newAxisVal = axisVal;
        if (!isDelete)
        {
            if (startIndex <= axisVal)
            {
                newAxisVal = axisVal + count;
            }
        }
        else
        {
            int delEnd = startIndex + count - 1;
            if (startIndex <= axisVal)
            {
                int overlap = Math.Min(axisVal, delEnd) - startIndex + 1;
                newAxisVal = Math.Max(0, axisVal - overlap);
            }
        }

        if (newAxisVal == axisVal) return;

        if (isRow) ySplit = newAxisVal;
        else xSplit = newAxisVal;

        if (xSplit <= 0 && ySplit <= 0)
        {
            pane.Remove();
            sheetView.Elements(S + "selection").Remove();
            return;
        }

        if (xSplit > 0) pane.SetAttributeValue("xSplit", xSplit.ToString(CultureInfo.InvariantCulture));
        else pane.Attribute("xSplit")?.Remove();

        if (ySplit > 0) pane.SetAttributeValue("ySplit", ySplit.ToString(CultureInfo.InvariantCulture));
        else pane.Attribute("ySplit")?.Remove();

        string topLeft = A1Notation.ToCellAddress(ySplit + 1, xSplit + 1);
        string activePane = (xSplit > 0 && ySplit > 0) ? "bottomRight" : (ySplit > 0 ? "bottomLeft" : "topRight");
        pane.SetAttributeValue("topLeftCell", topLeft);
        pane.SetAttributeValue("activePane", activePane);

        XElement? sel = sheetView.Element(S + "selection");
        if (sel is not null)
        {
            sel.SetAttributeValue("pane", activePane);
            sel.SetAttributeValue("activeCell", topLeft);
            sel.SetAttributeValue("sqref", topLeft);
        }
    }

    private static void ShiftProtectedRanges(XElement wsRoot, bool isRow, bool isDelete, int startIndex, int count)
    {
        XElement? prContainer = wsRoot.Element(S + "protectedRanges");
        if (prContainer is null) return;

        foreach (XElement pr in prContainer.Elements(S + "protectedRange").ToList())
        {
            if ((string?)pr.Attribute("sqref") is not { Length: > 0 } sqref) continue;
            string? shifted = ShiftSqrefString(sqref, isRow, isDelete, startIndex, count);
            if (shifted is null) pr.Remove();
            else pr.SetAttributeValue("sqref", shifted);
        }

        if (!prContainer.HasElements) prContainer.Remove();
    }

    private void ShiftDrawingAnchors(XElement wsRoot, string sheetPart, bool isRow, bool isDelete, int startIndex, int count)
    {
        XElement? drawingRef = wsRoot.Element(S + "drawing");
        string? rid = (string?)drawingRef?.Attribute(R + "id");
        if (string.IsNullOrEmpty(rid)) return;

        string relsPath = TemplatePackage.BuildRelsPath(sheetPart);
        if (!_package.XmlParts.TryGetValue(relsPath, out XDocument? relsDoc) || relsDoc.Root is null) return;

        string? target = relsDoc.Root.Elements()
            .Where(e => e.Name.LocalName == "Relationship" && string.Equals((string?)e.Attribute("Id"), rid, StringComparison.Ordinal))
            .Select(e => (string?)e.Attribute("Target"))
            .FirstOrDefault();
        if (string.IsNullOrEmpty(target)) return;

        string drawingPart = OoxmlPackageValidator.ResolveTargetPath(OoxmlPackageValidator.ResolveSourceDirectoryForRels(relsPath), target);
        if (!_package.XmlParts.TryGetValue(drawingPart, out XDocument? drwDoc) || drwDoc.Root is null) return;

        XName coordName = isRow ? Xdr + "row" : Xdr + "col";
        int maxZeroBased = (isRow ? A1CellAddress.MaxRow : A1CellAddress.MaxColumn) - 1;
        int editStart0 = startIndex - 1;
        int delEnd0 = editStart0 + count - 1;

        foreach (XElement anchor in drwDoc.Root.Elements())
        {
            if (anchor.Name != Xdr + "oneCellAnchor" && anchor.Name != Xdr + "twoCellAnchor") continue;
            ShiftAnchorMarker(anchor.Element(Xdr + "from"), coordName, isDelete, editStart0, delEnd0, count, maxZeroBased);
            ShiftAnchorMarker(anchor.Element(Xdr + "to"), coordName, isDelete, editStart0, delEnd0, count, maxZeroBased);
        }
    }

    private static void ShiftAnchorMarker(
        XElement? marker, XName coordName, bool isDelete, int editStart0, int delEnd0, int count, int maxZeroBased)
    {
        XElement? coordEl = marker?.Element(coordName);
        if (coordEl is null || !int.TryParse(coordEl.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int val))
        {
            return;
        }

        int updated = val;
        if (!isDelete)
        {
            if (val >= editStart0) updated = Math.Min(maxZeroBased, val + count);
        }
        else
        {
            if (val > delEnd0) updated = val - count;
            else if (val >= editStart0) updated = editStart0;
        }

        if (updated != val)
        {
            coordEl.Value = Math.Max(0, updated).ToString(CultureInfo.InvariantCulture);
        }
    }

    private void ShiftLegacyAndThreadedComments(string sheetPart, bool isRow, bool isDelete, int startIndex, int count)
    {
        string relsPath = TemplatePackage.BuildRelsPath(sheetPart);
        if (!_package.XmlParts.TryGetValue(relsPath, out XDocument? relsDoc) || relsDoc.Root is null) return;

        string sheetDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(relsPath);
        int delEnd = startIndex + count - 1;

        foreach (XElement rel in relsDoc.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
        {
            if (string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase)) continue;
            string? type = (string?)rel.Attribute("Type");
            string? target = (string?)rel.Attribute("Target");
            if (string.IsNullOrEmpty(type) || string.IsNullOrEmpty(target)) continue;

            string partPath = OoxmlPackageValidator.ResolveTargetPath(sheetDir, target);

            if (type.EndsWith("/comments", StringComparison.OrdinalIgnoreCase) &&
                _package.XmlParts.TryGetValue(partPath, out XDocument? commentsDoc) &&
                commentsDoc.Root?.Element(S + "commentList") is { } cmList)
            {
                foreach (XElement cm in cmList.Elements(S + "comment").ToList())
                {
                    if ((string?)cm.Attribute("ref") is not { Length: > 0 } cRef ||
                        !A1CellAddress.TryParse(cRef, out A1CellAddress addr)) continue;

                    if (!TryShiftSingleCellAddress(addr, isRow, isDelete, startIndex, delEnd, count, out A1CellAddress nextAddr))
                        cm.Remove();
                    else if (nextAddr != addr)
                        cm.SetAttributeValue("ref", nextAddr.ToA1String(includeAbsoluteMarkers: false));
                }
            }
            else if (type.EndsWith("/vmlDrawing", StringComparison.OrdinalIgnoreCase) &&
                     _package.BinaryParts.TryGetValue(partPath, out byte[]? vmlBytes))
            {
                ShiftVmlCommentShapes(partPath, vmlBytes, isRow, isDelete, startIndex, delEnd, count);
            }
            else if (type.EndsWith("/threadedComment", StringComparison.OrdinalIgnoreCase) &&
                     _package.XmlParts.TryGetValue(partPath, out XDocument? tcDoc) &&
                     tcDoc.Root is not null)
            {
                foreach (XElement tc in tcDoc.Root.Elements().Where(e => e.Name.LocalName == "threadedComment").ToList())
                {
                    if ((string?)tc.Attribute("ref") is not { Length: > 0 } cRef ||
                        !A1CellAddress.TryParse(cRef, out A1CellAddress addr)) continue;

                    if (!TryShiftSingleCellAddress(addr, isRow, isDelete, startIndex, delEnd, count, out A1CellAddress nextAddr))
                        tc.Remove();
                    else if (nextAddr != addr)
                        tc.SetAttributeValue("ref", nextAddr.ToA1String(includeAbsoluteMarkers: false));
                }
            }
        }
    }

    private void ShiftVmlCommentShapes(string vmlPartPath, byte[] vmlBytes, bool isRow, bool isDelete, int startIndex, int delEnd, int count)
    {
        XDocument vmlDoc;
        try
        {
            using var ms = new System.IO.MemoryStream(vmlBytes, writable: false);
            vmlDoc = OoxmlXmlSecurity.LoadSecureXDocument(ms);
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException)
        {
            return;
        }

        if (vmlDoc.Root is null) return;
        bool changed = false;

        foreach (XElement shape in vmlDoc.Root.Elements().Where(e => e.Name.LocalName == "shape").ToList())
        {
            XElement? clientData = shape.Elements().FirstOrDefault(e => e.Name.LocalName == "ClientData");
            if (clientData is null) continue;

            XElement? rowEl = clientData.Elements().FirstOrDefault(e => e.Name.LocalName == "Row");
            XElement? colEl = clientData.Elements().FirstOrDefault(e => e.Name.LocalName == "Column");
            if (rowEl is null || colEl is null) continue;
            if (!int.TryParse(rowEl.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int r0) ||
                !int.TryParse(colEl.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int c0))
            {
                continue;
            }

            var addr = new A1CellAddress(r0 + 1, c0 + 1);
            if (!TryShiftSingleCellAddress(addr, isRow, isDelete, startIndex, delEnd, count, out A1CellAddress nextAddr))
            {
                shape.Remove();
                changed = true;
            }
            else if (nextAddr != addr)
            {
                rowEl.Value = (nextAddr.Row - 1).ToString(CultureInfo.InvariantCulture);
                colEl.Value = (nextAddr.Column - 1).ToString(CultureInfo.InvariantCulture);
                XElement? anchorEl = clientData.Elements().FirstOrDefault(e => e.Name.LocalName == "Anchor");
                if (anchorEl is not null)
                {
                    int nr0 = nextAddr.Row - 1;
                    int nc0 = nextAddr.Column - 1;
                    anchorEl.Value = string.Create(CultureInfo.InvariantCulture,
                        $"{nc0 + 1}, 15, {nr0}, 2, {nc0 + 3}, 31, {nr0 + 4}, 9");
                }
                changed = true;
            }
        }

        if (changed)
        {
            _package.BinaryParts[vmlPartPath] = SpreadsheetCommentsXmlWriter.SerializeVmlUtf8(vmlDoc);
        }
    }

    private static bool TryShiftSingleCellAddress(
        A1CellAddress addr, bool isRow, bool isDelete, int startIndex, int delEnd, int count, out A1CellAddress updated)
    {
        int r = addr.Row;
        int c = addr.Column;
        if (isRow)
        {
            if (!isDelete)
            {
                if (r >= startIndex) r += count;
                if (r > A1CellAddress.MaxRow) { updated = default; return false; }
            }
            else
            {
                if (r >= startIndex && r <= delEnd) { updated = default; return false; }
                if (r > delEnd) r -= count;
            }
        }
        else
        {
            if (!isDelete)
            {
                if (c >= startIndex) c += count;
                if (c > A1CellAddress.MaxColumn) { updated = default; return false; }
            }
            else
            {
                if (c >= startIndex && c <= delEnd) { updated = default; return false; }
                if (c > delEnd) c -= count;
            }
        }

        updated = new A1CellAddress(r, c);
        return true;
    }
}
