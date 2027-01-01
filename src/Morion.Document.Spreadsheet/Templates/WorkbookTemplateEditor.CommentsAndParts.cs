using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Templates;

public sealed partial class WorkbookTemplateEditor
{
    private static readonly XNamespace VmlNs = "urn:schemas-microsoft-com:vml";
    private static readonly XNamespace OfficeVmlNs = "urn:schemas-microsoft-com:office:office";
    private static readonly XNamespace ExcelVmlNs = "urn:schemas-microsoft-com:office:excel";

    private int AddSharedStringElement(XElement srcSi)
    {
        if (srcSi.Element(S + "r") is null && srcSi.Element(S + "rPh") is null)
        {
            string plain = ExtractPlainTextSkippingPhonetic(srcSi);
            return GetOrAddSharedString(plain);
        }

        XDocument sstDoc = GetOrCreateSharedStringsDoc();
        XElement sst = sstDoc.Root!;
        int existingCount = sst.Elements(S + "si").Count();
        sst.Add(new XElement(srcSi));
        long currentCount = long.TryParse((string?)sst.Attribute("count"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long c) ? c : existingCount;
        int newUnique = existingCount + 1;
        sst.SetAttributeValue("count", Math.Max(currentCount + 1, newUnique).ToString(CultureInfo.InvariantCulture));
        sst.SetAttributeValue("uniqueCount", newUnique.ToString(CultureInfo.InvariantCulture));
        return existingCount;
    }

    private string CopyCommentsDependency(TemplatePackage tempPkg, string srcCommentsPart, string newSheetPart)
    {
        int num = FindNextUnusedPartNumber("xl/comments", ".xml");
        string dstPart = $"xl/comments{num.ToString(CultureInfo.InvariantCulture)}.xml";
        _package.XmlParts[dstPart] = new XDocument(tempPkg.GetRequiredXml(srcCommentsPart));
        _package.SetOverrideContentType(dstPart, SpreadsheetCommentsXmlWriter.CtComments);
        return _package.AddRelationship(newSheetPart, SpreadsheetCommentsXmlWriter.RelComments, $"../comments{num.ToString(CultureInfo.InvariantCulture)}.xml");
    }

    private string CopyVmlDependency(TemplatePackage tempPkg, string srcVmlPart, string newSheetPart)
    {
        int num = FindNextUnusedPartNumber("xl/drawings/vmlDrawing", ".vml");
        string dstPart = $"xl/drawings/vmlDrawing{num.ToString(CultureInfo.InvariantCulture)}.vml";
        if (tempPkg.BinaryParts.TryGetValue(srcVmlPart, out byte[]? bytes))
            _package.BinaryParts[dstPart] = (byte[])bytes.Clone();
        else if (tempPkg.XmlParts.TryGetValue(srcVmlPart, out XDocument? vmlDoc))
            _package.BinaryParts[dstPart] = SpreadsheetCommentsXmlWriter.SerializeVmlUtf8(vmlDoc);

        _package.EnsureDefaultContentType("vml", SpreadsheetCommentsXmlWriter.CtVmlDrawing);
        return _package.AddRelationship(newSheetPart, SpreadsheetCommentsXmlWriter.RelVmlDrawing, $"../drawings/vmlDrawing{num.ToString(CultureInfo.InvariantCulture)}.vml");
    }

    private string CopyThreadedCommentsDependency(TemplatePackage tempPkg, string srcTcPart, string newSheetPart)
    {
        MergeTempPersons(tempPkg);
        int num = FindNextUnusedPartNumber("xl/threadedComments/threadedComment", ".xml");
        string dstPart = $"xl/threadedComments/threadedComment{num.ToString(CultureInfo.InvariantCulture)}.xml";
        _package.XmlParts[dstPart] = new XDocument(tempPkg.GetRequiredXml(srcTcPart));
        _package.SetOverrideContentType(dstPart, SpreadsheetCommentsXmlWriter.CtThreadedComments);
        return _package.AddRelationship(newSheetPart, SpreadsheetCommentsXmlWriter.RelThreadedComments, $"../threadedComments/threadedComment{num.ToString(CultureInfo.InvariantCulture)}.xml");
    }

    private void AddWorksheetBreak(string sheetName, string containerName, int id, int maxCoord)
    {
        XElement wsRoot = ResolveWorksheetDocument(sheetName).Root ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        XElement? container = wsRoot.Element(S + containerName);
        if (container is null)
        {
            container = new XElement(S + containerName);
            TemplateXmlHelpers.InsertElementInSchemaOrder(wsRoot, container, WorksheetChildOrder);
        }

        string idStr = id.ToString(CultureInfo.InvariantCulture);
        if (!container.Elements(S + "brk").Any(b => string.Equals((string?)b.Attribute("id"), idStr, StringComparison.Ordinal)))
        {
            container.Add(new XElement(S + "brk",
                new XAttribute("id", idStr),
                new XAttribute("max", maxCoord.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("man", "1")));
        }

        int total = container.Elements(S + "brk").Count();
        container.SetAttributeValue("count", total.ToString(CultureInfo.InvariantCulture));
        container.SetAttributeValue("manualBreakCount", total.ToString(CultureInfo.InvariantCulture));
    }

    private static void UpsertHeaderFooterChild(XElement hf, string localName, string? value)
    {
        if (value is null) return;
        hf.Element(S + localName)?.Remove();
        if (value.Length > 0)
        {
            TemplateXmlHelpers.InsertElementInSchemaOrder(
                hf,
                new XElement(S + localName, OoxmlXmlSecurity.StripInvalidXmlChars(value)),
                HeaderFooterChildOrder);
        }
    }

    private int AddRichSharedString(IReadOnlyList<ExcelRichTextRun> runs)
    {
        XDocument sstDoc = GetOrCreateSharedStringsDoc();
        XElement sst = sstDoc.Root!;
        int existingCount = sst.Elements(S + "si").Count();
        var si = new XElement(S + "si");
        SpreadsheetCommentsXmlWriter.AppendRichTextRuns(si, runs, S);
        sst.Add(si);

        long currentCount = long.TryParse((string?)sst.Attribute("count"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long c) ? c : existingCount;
        int newUnique = existingCount + 1;
        sst.SetAttributeValue("count", Math.Max(currentCount + 1, newUnique).ToString(CultureInfo.InvariantCulture));
        sst.SetAttributeValue("uniqueCount", newUnique.ToString(CultureInfo.InvariantCulture));
        return existingCount;
    }

    private string? FindLinkedSheetPartByRelSuffix(string sheetPart, string suffix)
    {
        string relsPath = TemplatePackage.BuildRelsPath(sheetPart);
        if (!_package.XmlParts.TryGetValue(relsPath, out XDocument? relsDoc) || relsDoc.Root is null) return null;
        string sheetDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(relsPath);
        foreach (XElement rel in relsDoc.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
        {
            string? type = (string?)rel.Attribute("Type");
            string? target = (string?)rel.Attribute("Target");
            if (!string.IsNullOrEmpty(type) && type.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(target))
            {
                return OoxmlPackageValidator.ResolveTargetPath(sheetDir, target);
            }
        }
        return null;
    }

    private string EnsureSheetCommentsPart(string sheetPart)
    {
        string? existing = FindLinkedSheetPartByRelSuffix(sheetPart, "/comments");
        if (existing is not null && _package.XmlParts.ContainsKey(existing)) return existing;

        int num = FindNextUnusedPartNumber("xl/comments", ".xml");
        string part = $"xl/comments{num.ToString(CultureInfo.InvariantCulture)}.xml";
        _package.XmlParts[part] = new XDocument(
            new XDeclaration("1.0", "utf-8", "yes"),
            new XElement(S + "comments", new XElement(S + "authors"), new XElement(S + "commentList")));
        _package.SetOverrideContentType(part, SpreadsheetCommentsXmlWriter.CtComments);
        _package.AddRelationship(sheetPart, SpreadsheetCommentsXmlWriter.RelComments, TemplatePackage.BuildRelativeTarget("xl/worksheets", part));
        return part;
    }

    private void UpdateVmlDrawingForSheetComments(XElement wsRoot, string sheetPart, string commentsPart, XElement commentList)
    {
        var desiredCells = new List<(int Row0, int Col0)>();
        var desiredSet = new HashSet<(int Row0, int Col0)>();
        foreach (XElement cm in commentList.Elements(S + "comment"))
        {
            if ((string?)cm.Attribute("ref") is { Length: > 0 } r && A1CellAddress.TryParse(r.Trim(), out A1CellAddress addr))
            {
                var coord = (Math.Max(0, addr.Row - 1), Math.Max(0, addr.Column - 1));
                if (desiredSet.Add(coord)) desiredCells.Add(coord);
            }
        }

        string? existingVmlPart = FindLinkedSheetPartByRelSuffix(sheetPart, "/vmlDrawing");

        if (desiredCells.Count == 0)
        {
            RemoveSheetRelationshipAndPart(sheetPart, "/comments", commentsPart);

            if (existingVmlPart is not null && TryLoadVmlDocument(existingVmlPart, out XDocument? existingVmlDoc) && existingVmlDoc?.Root is not null)
            {
                foreach (XElement shape in existingVmlDoc.Root.Elements().Where(IsVmlNoteShape).ToList())
                {
                    shape.Remove();
                }

                bool hasOtherShapes = existingVmlDoc.Root.Elements().Any(e => e.Name.LocalName == "shape");
                if (hasOtherShapes)
                {
                    _package.BinaryParts[existingVmlPart] = SpreadsheetCommentsXmlWriter.SerializeVmlUtf8(existingVmlDoc);
                    _package.XmlParts.Remove(existingVmlPart);
                    return;
                }
            }

            wsRoot.Element(S + "legacyDrawing")?.Remove();
            if (existingVmlPart is not null)
            {
                RemoveSheetRelationshipAndPart(sheetPart, "/vmlDrawing", existingVmlPart);
            }
            return;
        }

        string vmlPart;
        XDocument? vmlDoc = null;
        if (existingVmlPart is not null)
        {
            vmlPart = existingVmlPart;
            TryLoadVmlDocument(existingVmlPart, out vmlDoc);
        }
        else
        {
            int num = FindNextUnusedPartNumber("xl/drawings/vmlDrawing", ".vml");
            vmlPart = $"xl/drawings/vmlDrawing{num.ToString(CultureInfo.InvariantCulture)}.vml";
            string rid = _package.AddRelationship(sheetPart, SpreadsheetCommentsXmlWriter.RelVmlDrawing, TemplatePackage.BuildRelativeTarget("xl/worksheets", vmlPart));
            wsRoot.Element(S + "legacyDrawing")?.Remove();
            TemplateXmlHelpers.InsertElementInSchemaOrder(wsRoot, new XElement(S + "legacyDrawing", new XAttribute(R + "id", rid)), WorksheetChildOrder);
        }

        if (vmlDoc?.Root is null)
        {
            var items = desiredCells.Select(c => new ExcelLegacyCommentInfo(
                SpreadsheetReferenceHelper.ToCellRef(c.Row0 + 1, c.Col0 + 1), string.Empty, string.Empty)).ToList();
            _package.BinaryParts[vmlPart] = SpreadsheetCommentsXmlWriter.SerializeVmlUtf8(
                SpreadsheetCommentsXmlWriter.BuildVmlDrawingXml(items, 1));
            _package.XmlParts.Remove(vmlPart);
            _package.EnsureDefaultContentType("vml", SpreadsheetCommentsXmlWriter.CtVmlDrawing);
            return;
        }

        XElement vmlRoot = vmlDoc.Root;
        EnsureVmlNamespacesAndNoteShapeType(vmlRoot);

        var keptCoords = new HashSet<(int Row0, int Col0)>();
        int maxShapeId = 1024;
        int maxZIndex = 0;

        foreach (XElement shape in vmlRoot.Elements().Where(e => e.Name.LocalName == "shape").ToList())
        {
            if (TryParseVmlShapeNumericId((string?)shape.Attribute("id"), out int sid) && sid > maxShapeId)
                maxShapeId = sid;
            maxZIndex++;

            if (!IsVmlNoteShape(shape)) continue;

            if (TryGetVmlNoteCoord(shape, out (int Row0, int Col0) coord) && desiredSet.Contains(coord) && keptCoords.Add(coord))
            {
                continue;
            }

            shape.Remove();
        }

        int nextShapeId = maxShapeId + 1;
        int nextZ = maxZIndex + 1;
        foreach ((int row0, int col0) in desiredCells)
        {
            if (keptCoords.Contains((row0, col0))) continue;
            vmlRoot.Add(BuildVmlNoteShape(row0, col0, nextShapeId++, nextZ++));
        }

        _package.BinaryParts[vmlPart] = SpreadsheetCommentsXmlWriter.SerializeVmlUtf8(vmlDoc);
        _package.XmlParts.Remove(vmlPart);
        _package.EnsureDefaultContentType("vml", SpreadsheetCommentsXmlWriter.CtVmlDrawing);
    }

    private bool TryLoadVmlDocument(string vmlPart, out XDocument? vmlDoc)
    {
        vmlDoc = null;
        if (_package.XmlParts.TryGetValue(vmlPart, out XDocument? existingXml) && existingXml.Root is not null)
        {
            vmlDoc = new XDocument(existingXml);
            return true;
        }

        if (_package.BinaryParts.TryGetValue(vmlPart, out byte[]? vmlBytes) && vmlBytes.Length > 0)
        {
            try
            {
                using var ms = new MemoryStream(vmlBytes, writable: false);
                vmlDoc = OoxmlXmlSecurity.LoadSecureXDocument(ms);
                return vmlDoc.Root is not null;
            }
            catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException)
            {
                return false;
            }
        }

        return false;
    }

    private void RemoveSheetRelationshipAndPart(string sheetPart, string relTypeSuffix, string partPath)
    {
        string relsPath = TemplatePackage.BuildRelsPath(sheetPart);
        if (_package.XmlParts.TryGetValue(relsPath, out XDocument? relsDoc) && relsDoc.Root is not null)
        {
            string sheetDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(relsPath);
            foreach (XElement rel in relsDoc.Root.Elements().Where(e => e.Name.LocalName == "Relationship").ToList())
            {
                string? type = (string?)rel.Attribute("Type");
                string? target = (string?)rel.Attribute("Target");
                if (!string.IsNullOrEmpty(type) &&
                    type.EndsWith(relTypeSuffix, StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrEmpty(target) &&
                    string.Equals(OoxmlPackageValidator.ResolveTargetPath(sheetDir, target), partPath, StringComparison.OrdinalIgnoreCase))
                {
                    rel.Remove();
                }
            }
        }

        if (!IsPartReferencedInAnyRels(partPath))
        {
            _package.XmlParts.Remove(partPath);
            _package.BinaryParts.Remove(partPath);
            _package.XmlParts.Remove(TemplatePackage.BuildRelsPath(partPath));
            _package.RemoveOverrideContentType(partPath);
        }
    }

    private static bool IsVmlNoteShape(XElement el)
    {
        if (el.Name.LocalName != "shape") return false;
        XElement? clientData = el.Elements().FirstOrDefault(e => e.Name.LocalName == "ClientData");
        return string.Equals((string?)clientData?.Attribute("ObjectType"), "Note", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryGetVmlNoteCoord(XElement shape, out (int Row0, int Col0) coord)
    {
        coord = default;
        XElement? clientData = shape.Elements().FirstOrDefault(e => e.Name.LocalName == "ClientData");
        if (clientData is null) return false;
        XElement? rowEl = clientData.Elements().FirstOrDefault(e => e.Name.LocalName == "Row");
        XElement? colEl = clientData.Elements().FirstOrDefault(e => e.Name.LocalName == "Column");
        if (rowEl is not null && colEl is not null &&
            int.TryParse(rowEl.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int r0) &&
            int.TryParse(colEl.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int c0))
        {
            coord = (r0, c0);
            return true;
        }
        return false;
    }

    private static bool TryParseVmlShapeNumericId(string? idAttr, out int num)
    {
        num = 0;
        if (string.IsNullOrEmpty(idAttr)) return false;
        int idx = idAttr.LastIndexOf('s');
        return idx >= 0 && idx + 1 < idAttr.Length &&
               int.TryParse(idAttr.AsSpan(idx + 1), NumberStyles.None, CultureInfo.InvariantCulture, out num);
    }

    private static void EnsureVmlNamespacesAndNoteShapeType(XElement vmlRoot)
    {
        if (vmlRoot.GetPrefixOfNamespace(VmlNs) is null && vmlRoot.Attribute(XNamespace.Xmlns + "v") is null)
            vmlRoot.Add(new XAttribute(XNamespace.Xmlns + "v", VmlNs.NamespaceName));
        if (vmlRoot.GetPrefixOfNamespace(OfficeVmlNs) is null && vmlRoot.Attribute(XNamespace.Xmlns + "o") is null)
            vmlRoot.Add(new XAttribute(XNamespace.Xmlns + "o", OfficeVmlNs.NamespaceName));
        if (vmlRoot.GetPrefixOfNamespace(ExcelVmlNs) is null && vmlRoot.Attribute(XNamespace.Xmlns + "x") is null)
            vmlRoot.Add(new XAttribute(XNamespace.Xmlns + "x", ExcelVmlNs.NamespaceName));

        bool hasNoteShapeType = vmlRoot.Elements().Any(e =>
            e.Name.LocalName == "shapetype" &&
            string.Equals((string?)e.Attribute("id"), "_x0000_t202", StringComparison.OrdinalIgnoreCase));
        if (!hasNoteShapeType)
        {
            var shapeType = new XElement(VmlNs + "shapetype",
                new XAttribute("id", "_x0000_t202"),
                new XAttribute("coordsize", "21600,21600"),
                new XAttribute(OfficeVmlNs + "spt", "202"),
                new XAttribute("path", "m,l,21600r21600,l21600,xe"),
                new XElement(VmlNs + "stroke", new XAttribute("joinstyle", "miter")),
                new XElement(VmlNs + "path",
                    new XAttribute("gradientshapeok", "t"),
                    new XAttribute(OfficeVmlNs + "connecttype", "rect")));

            XElement? layout = vmlRoot.Elements().FirstOrDefault(e => e.Name.LocalName == "shapelayout");
            if (layout is not null) layout.AddAfterSelf(shapeType);
            else vmlRoot.AddFirst(shapeType);
        }
    }

    private static XElement BuildVmlNoteShape(int row0, int col0, int shapeId, int zIndex)
    {
        int fromCol = col0 + 1;
        int toCol = fromCol + 2;
        int fromRow = row0;
        int toRow = row0 + 4;
        string anchor = string.Create(CultureInfo.InvariantCulture, $"{fromCol}, 15, {fromRow}, 2, {toCol}, 31, {toRow}, 9");

        return new XElement(VmlNs + "shape",
            new XAttribute("id", string.Create(CultureInfo.InvariantCulture, $"_x0000_s{shapeId}")),
            new XAttribute("type", "#_x0000_t202"),
            new XAttribute("style", string.Create(CultureInfo.InvariantCulture,
                $"position:absolute;margin-left:59.25pt;margin-top:1.5pt;width:108pt;height:59.25pt;z-index:{zIndex};visibility:hidden")),
            new XAttribute("fillcolor", "#ffffe1"),
            new XAttribute(OfficeVmlNs + "insetmode", "auto"),
            new XElement(VmlNs + "fill", new XAttribute("color2", "#ffffe1")),
            new XElement(VmlNs + "shadow", new XAttribute("on", "t"), new XAttribute("color", "black"), new XAttribute("obscured", "t")),
            new XElement(VmlNs + "path", new XAttribute(OfficeVmlNs + "connecttype", "none")),
            new XElement(VmlNs + "textbox", new XAttribute("style", "mso-direction-alt:auto"), new XElement("div", new XAttribute("style", "text-align:left"))),
            new XElement(ExcelVmlNs + "ClientData",
                new XAttribute("ObjectType", "Note"),
                new XElement(ExcelVmlNs + "MoveWithCells"),
                new XElement(ExcelVmlNs + "SizeWithCells"),
                new XElement(ExcelVmlNs + "Anchor", anchor),
                new XElement(ExcelVmlNs + "AutoFill", "False"),
                new XElement(ExcelVmlNs + "Row", row0.ToString(CultureInfo.InvariantCulture)),
                new XElement(ExcelVmlNs + "Column", col0.ToString(CultureInfo.InvariantCulture))));
    }

    private string EnsureWorkbookPerson(string displayName)
    {
        const string personPart = "xl/persons/person.xml";
        XNamespace xltc = SpreadsheetCommentsXmlWriter.Xltc;
        if (!_package.XmlParts.TryGetValue(personPart, out XDocument? personDoc) || personDoc.Root is null)
        {
            personDoc = new XDocument(
                new XDeclaration("1.0", "utf-8", "yes"),
                new XElement(xltc + "personList", new XAttribute(XNamespace.Xmlns + "xltc", xltc.NamespaceName)));
            _package.XmlParts[personPart] = personDoc;
            _package.SetOverrideContentType(personPart, SpreadsheetCommentsXmlWriter.CtPersons);
            XDocument wbRels = _package.GetOrCreateRels(MainPartPath);
            if (!wbRels.Descendants().Any(e => e.Name.LocalName == "Relationship" &&
                string.Equals((string?)e.Attribute("Type"), SpreadsheetCommentsXmlWriter.RelPersons, StringComparison.OrdinalIgnoreCase)))
            {
                _package.AddRelationship(MainPartPath, SpreadsheetCommentsXmlWriter.RelPersons, "persons/person.xml");
            }
        }

        foreach (XElement p in personDoc.Root!.Elements().Where(e => e.Name.LocalName == "person"))
        {
            if (string.Equals((string?)p.Attribute("displayName"), displayName, StringComparison.OrdinalIgnoreCase) &&
                (string?)p.Attribute("id") is { Length: > 0 } existingId)
            {
                return existingId;
            }
        }

        string newId = SpreadsheetCommentsXmlWriter.CreateDeterministicBracedGuid($"person:{displayName}");
        personDoc.Root.Add(new XElement(xltc + "person",
            new XAttribute("displayName", OoxmlXmlSecurity.StripInvalidXmlChars(displayName)),
            new XAttribute("id", newId),
            new XAttribute("userId", OoxmlXmlSecurity.StripInvalidXmlChars(displayName)),
            new XAttribute("providerId", "None")));
        return newId;
    }

    private string EnsureSheetThreadedCommentsPart(string sheetPart)
    {
        string? existing = FindLinkedSheetPartByRelSuffix(sheetPart, "/threadedComment");
        if (existing is not null && _package.XmlParts.ContainsKey(existing)) return existing;

        int num = FindNextUnusedPartNumber("xl/threadedComments/threadedComment", ".xml");
        string part = $"xl/threadedComments/threadedComment{num.ToString(CultureInfo.InvariantCulture)}.xml";
        XNamespace xltc = SpreadsheetCommentsXmlWriter.Xltc;
        _package.XmlParts[part] = new XDocument(
            new XDeclaration("1.0", "utf-8", "yes"),
            new XElement(xltc + "ThreadedComments", new XAttribute(XNamespace.Xmlns + "xltc", xltc.NamespaceName)));
        _package.SetOverrideContentType(part, SpreadsheetCommentsXmlWriter.CtThreadedComments);
        _package.AddRelationship(sheetPart, SpreadsheetCommentsXmlWriter.RelThreadedComments, TemplatePackage.BuildRelativeTarget("xl/worksheets", part));
        return part;
    }

    private string CopyPivotTableDependency(
        TemplatePackage tempPkg,
        string srcPivotPart,
        string newSheetPart,
        Dictionary<int, int>? srcToDestPivotCacheId = null,
        HashSet<string>? usedPivotNames = null,
        Dictionary<string, string>? pivotNameMap = null,
        Dictionary<string, string>? tableRenameMap = null)
    {
        int ptNum = FindNextUnusedPartNumber("xl/pivotTables/pivotTable", ".xml");
        string dstPivotPart = $"xl/pivotTables/pivotTable{ptNum.ToString(CultureInfo.InvariantCulture)}.xml";
        XDocument ptDoc = new(tempPkg.GetRequiredXml(srcPivotPart));

        int oldCacheId = ptDoc.Root is not null ? ParseIntAttr(ptDoc.Root, "cacheId", 0) : 0;
        int newCacheId = FindMaxExistingPivotCacheId() + 1;
        if (oldCacheId > 0 && srcToDestPivotCacheId is not null)
        {
            srcToDestPivotCacheId[oldCacheId] = newCacheId;
        }
        if (ptDoc.Root is not null)
        {
            ptDoc.Root.SetAttributeValue("cacheId", newCacheId.ToString(CultureInfo.InvariantCulture));
            usedPivotNames ??= CollectRootNames("xl/pivotTables/pivotTable", ".xml");
            string rawPivotName = ((string?)ptDoc.Root.Attribute("name") ?? $"PivotTable{ptNum.ToString(CultureInfo.InvariantCulture)}").Trim();
            string uniquePivotName = AllocateUniqueNamedItem(rawPivotName, usedPivotNames, "PivotTable");
            ptDoc.Root.SetAttributeValue("name", uniquePivotName);
            if (pivotNameMap is not null && !string.Equals(rawPivotName, uniquePivotName, StringComparison.OrdinalIgnoreCase))
            {
                pivotNameMap[rawPivotName] = uniquePivotName;
            }
        }

        string srcPtRelsPath = TemplatePackage.BuildRelsPath(srcPivotPart);
        if (tempPkg.XmlParts.TryGetValue(srcPtRelsPath, out XDocument? srcPtRels) && srcPtRels.Root is not null)
        {
            string srcPtDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(srcPtRelsPath);
            foreach (XElement rel in srcPtRels.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
            {
                string? type = (string?)rel.Attribute("Type");
                string? target = (string?)rel.Attribute("Target");
                if (!string.Equals(type, RelPivotCacheDef, StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(target))
                {
                    continue;
                }

                string srcCacheDefPart = OoxmlPackageValidator.ResolveTargetPath(srcPtDir, target);
                int cacheNum = FindNextUnusedPartNumber("xl/pivotCache/pivotCacheDefinition", ".xml");
                string dstCacheDefPart = $"xl/pivotCache/pivotCacheDefinition{cacheNum.ToString(CultureInfo.InvariantCulture)}.xml";
                XDocument cacheDefDoc = new(tempPkg.GetRequiredXml(srcCacheDefPart));

                if (tableRenameMap is { Count: > 0 } && cacheDefDoc.Root is not null)
                {
                    foreach (XElement wsSrc in cacheDefDoc.Root.Descendants().Where(e => e.Name.LocalName == "worksheetSource"))
                    {
                        if ((string?)wsSrc.Attribute("name") is { Length: > 0 } oldTableName &&
                            tableRenameMap.TryGetValue(oldTableName, out string? renamedTable))
                        {
                            wsSrc.SetAttributeValue("name", renamedTable);
                        }
                    }
                }

                string srcCacheRelsPath = TemplatePackage.BuildRelsPath(srcCacheDefPart);
                if (tempPkg.XmlParts.TryGetValue(srcCacheRelsPath, out XDocument? srcCacheRels) && srcCacheRels.Root is not null)
                {
                    var cacheRidMap = new Dictionary<string, string>(StringComparer.Ordinal);
                    string srcCacheDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(srcCacheRelsPath);
                    foreach (XElement cRel in srcCacheRels.Root.Elements().Where(e => e.Name.LocalName == "Relationship"))
                    {
                        string? cType = (string?)cRel.Attribute("Type");
                        string? cTarget = (string?)cRel.Attribute("Target");
                        string? oldCid = (string?)cRel.Attribute("Id");
                        if (!string.Equals(cType, RelPivotCacheRecords, StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(cTarget))
                            continue;

                        string srcRecPart = OoxmlPackageValidator.ResolveTargetPath(srcCacheDir, cTarget);
                        int recNum = FindNextUnusedPartNumber("xl/pivotCache/pivotCacheRecords", ".xml");
                        string dstRecPart = $"xl/pivotCache/pivotCacheRecords{recNum.ToString(CultureInfo.InvariantCulture)}.xml";
                        _package.XmlParts[dstRecPart] = new XDocument(tempPkg.GetRequiredXml(srcRecPart));
                        _package.SetOverrideContentType(dstRecPart, PivotCacheRecordsContentType);
                        string newRecRid = _package.AddRelationship(dstCacheDefPart, RelPivotCacheRecords, $"pivotCacheRecords{recNum.ToString(CultureInfo.InvariantCulture)}.xml");
                        if (!string.IsNullOrEmpty(oldCid)) cacheRidMap[oldCid] = newRecRid;
                    }

                    if (cacheRidMap.Count > 0 && cacheDefDoc.Root is not null)
                        RemapRidAttrsSinglePass(cacheDefDoc.Root, cacheRidMap);
                }

                _package.XmlParts[dstCacheDefPart] = cacheDefDoc;
                _package.SetOverrideContentType(dstCacheDefPart, PivotCacheDefContentType);
                _package.AddRelationship(dstPivotPart, RelPivotCacheDef, $"../pivotCache/pivotCacheDefinition{cacheNum.ToString(CultureInfo.InvariantCulture)}.xml");

                string wbCacheRid = _package.AddRelationship(MainPartPath, RelPivotCacheDef, $"pivotCache/pivotCacheDefinition{cacheNum.ToString(CultureInfo.InvariantCulture)}.xml");
                XElement wbRoot = _package.GetRequiredXml(MainPartPath).Root!;
                XElement? pivotCaches = wbRoot.Element(S + "pivotCaches");
                if (pivotCaches is null)
                {
                    pivotCaches = new XElement(S + "pivotCaches");
                    TemplateXmlHelpers.InsertElementInSchemaOrder(wbRoot, pivotCaches, WorkbookChildOrder);
                }
                pivotCaches.Add(new XElement(S + "pivotCache",
                    new XAttribute("cacheId", newCacheId.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute(R + "id", wbCacheRid)));
            }
        }

        _package.XmlParts[dstPivotPart] = ptDoc;
        _package.SetOverrideContentType(dstPivotPart, PivotTableContentType);
        return _package.AddRelationship(newSheetPart, RelPivotTable, $"../pivotTables/pivotTable{ptNum.ToString(CultureInfo.InvariantCulture)}.xml");
    }

    private int FindMaxExistingPivotCacheId()
    {
        int maxId = 0;
        XElement? wbRoot = _package.GetRequiredXml(MainPartPath).Root;
        foreach (XElement pc in wbRoot?.Element(S + "pivotCaches")?.Elements(S + "pivotCache") ?? Enumerable.Empty<XElement>())
        {
            int id = ParseIntAttr(pc, "cacheId", 0);
            if (id > maxId) maxId = id;
        }
        return maxId;
    }

    private void PruneOrphanedPivotCaches()
    {
        XElement? wbRoot = _package.GetRequiredXml(MainPartPath).Root;
        XElement? pivotCaches = wbRoot?.Element(S + "pivotCaches");
        if (pivotCaches is null) return;

        var liveCacheIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, XDocument> kvp in _package.XmlParts)
        {
            if (kvp.Key.StartsWith("xl/pivotTables/pivotTable", StringComparison.OrdinalIgnoreCase) &&
                kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) &&
                (string?)kvp.Value.Root?.Attribute("cacheId") is { Length: > 0 } cid)
            {
                liveCacheIds.Add(cid);
            }
        }

        XDocument wbRels = _package.GetOrCreateRels(MainPartPath);
        foreach (XElement pc in pivotCaches.Elements(S + "pivotCache").ToList())
        {
            string? cacheId = (string?)pc.Attribute("cacheId");
            if (!string.IsNullOrEmpty(cacheId) && liveCacheIds.Contains(cacheId))
            {
                continue;
            }

            string? rid = (string?)pc.Attribute(R + "id");
            pc.Remove();
            if (!string.IsNullOrEmpty(rid))
            {
                XElement? rel = wbRels.Root?.Elements().FirstOrDefault(e =>
                    e.Name.LocalName == "Relationship" && string.Equals((string?)e.Attribute("Id"), rid, StringComparison.Ordinal));
                string? target = (string?)rel?.Attribute("Target");
                rel?.Remove();
                if (!string.IsNullOrEmpty(target))
                {
                    string cachePart = OoxmlPackageValidator.ResolveTargetPath("xl", target);
                    RemoveExclusivePartGraphIfUnreferenced(cachePart);
                }
            }
        }

        if (!pivotCaches.HasElements)
        {
            pivotCaches.Remove();
        }
    }

    private void MergeTempPersons(TemplatePackage tempPkg)
    {
        const string personPart = "xl/persons/person.xml";
        if (!tempPkg.XmlParts.TryGetValue(personPart, out XDocument? srcPersons) || srcPersons.Root is null) return;

        foreach (XElement p in srcPersons.Root.Elements().Where(e => e.Name.LocalName == "person"))
        {
            string? id = (string?)p.Attribute("id");
            string? display = (string?)p.Attribute("displayName");
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(display)) continue;

            XNamespace xltc = SpreadsheetCommentsXmlWriter.Xltc;
            if (!_package.XmlParts.TryGetValue(personPart, out XDocument? dstPersons) || dstPersons.Root is null)
            {
                dstPersons = new XDocument(
                    new XDeclaration("1.0", "utf-8", "yes"),
                    new XElement(xltc + "personList", new XAttribute(XNamespace.Xmlns + "xltc", xltc.NamespaceName)));
                _package.XmlParts[personPart] = dstPersons;
                _package.SetOverrideContentType(personPart, SpreadsheetCommentsXmlWriter.CtPersons);
                _package.AddRelationship(MainPartPath, SpreadsheetCommentsXmlWriter.RelPersons, "persons/person.xml");
            }

            if (!dstPersons.Root!.Elements().Any(e => e.Name.LocalName == "person" && string.Equals((string?)e.Attribute("id"), id, StringComparison.OrdinalIgnoreCase)))
            {
                dstPersons.Root.Add(new XElement(p));
            }
        }
    }

    private static XElement CreateAndAddFirst(XElement parent, XElement child)
    {
        parent.AddFirst(child);
        return child;
    }

    private static XElement CreateAndAdd(XElement parent, XElement child)
    {
        parent.Add(child);
        return child;
    }
}
