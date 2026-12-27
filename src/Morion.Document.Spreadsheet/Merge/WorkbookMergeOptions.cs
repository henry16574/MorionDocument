using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Spreadsheet;
using Morion.Document.Templates;

namespace Morion.Document.Merge;

/// <summary>
/// Options controlling SpreadsheetML (<c>.xlsx</c>) workbook merging.
/// </summary>
public sealed class WorkbookMergeOptions
{
    /// <summary>Gets or sets the deduplicate sheet names.</summary>
    public bool DeduplicateSheetNames { get; set; } = true;
    /// <summary>Gets or sets the enable full calc on load.</summary>
    public bool EnableFullCalcOnLoad { get; set; } = true;
}

internal sealed class WorkbookStylesMergeState
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string MainPartPath = "xl/workbook.xml";
    private const string StylesPartPath = "xl/styles.xml";
    private const string RelStyles = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles";
    private const string StylesContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml";
    private static readonly string[] StyleSheetChildOrder =
    {
        "numFmts", "fonts", "fills", "borders", "cellStyleXfs", "cellXfs",
        "cellStyles", "dxfs", "tableStyles", "colors", "extLst"
    };

    private readonly XElement _root;
    private XElement? _numFmts;
    private readonly XElement _fonts, _fills, _borders, _cellXfs;
    private XElement? _dxfs;
    private readonly Dictionary<string, int> _numFmtCodeToId = new(StringComparer.Ordinal);
    private int _maxCustomNumFmtId = 163;
    private readonly Dictionary<string, int> _fontKeys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _fillKeys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _borderKeys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _xfKeys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _dxfKeys = new(StringComparer.Ordinal);
    private int _fontCount, _fillCount, _borderCount, _xfCount, _dxfCount;

    public WorkbookStylesMergeState(TemplatePackage basePkg)
    {
        if (!basePkg.XmlParts.TryGetValue(StylesPartPath, out XDocument? stylesDoc) || stylesDoc.Root is null)
        {
            stylesDoc = new SpreadsheetStylesRegistry("Segoe UI", 11).BuildStylesXml();
            basePkg.XmlParts[StylesPartPath] = stylesDoc;
            basePkg.SetOverrideContentType(StylesPartPath, StylesContentType);
            MergePackageHelpers.EnsureRelationship(basePkg, MainPartPath, RelStyles, "styles.xml");
        }

        _root = stylesDoc.Root!;
        _numFmts = _root.Element(S + "numFmts");
        if (_numFmts is not null)
        {
            foreach (XElement nf in _numFmts.Elements(S + "numFmt"))
            {
                string? code = (string?)nf.Attribute("formatCode");
                if (int.TryParse((string?)nf.Attribute("numFmtId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id))
                {
                    if (id > _maxCustomNumFmtId) _maxCustomNumFmtId = id;
                    if (!string.IsNullOrEmpty(code)) _numFmtCodeToId.TryAdd(code, id);
                }
            }
        }

        _fonts = GetOrCreateSection("fonts", ref _fontCount, "font", _fontKeys);
        _fills = GetOrCreateSection("fills", ref _fillCount, "fill", _fillKeys);
        _borders = GetOrCreateSection("borders", ref _borderCount, "border", _borderKeys);
        _cellXfs = GetOrCreateSection("cellXfs", ref _xfCount, "xf", _xfKeys);
        _dxfs = _root.Element(S + "dxfs");
        if (_dxfs is not null)
        {
            foreach (XElement dxf in _dxfs.Elements(S + "dxf"))
                _dxfKeys.TryAdd(MergePackageHelpers.CanonicalXmlKey(dxf), _dxfCount++);
        }
    }

    public (Dictionary<int, int> XfMap, Dictionary<int, int> DxfMap) MergeFrom(TemplatePackage srcPkg)
    {
        var xfMap = new Dictionary<int, int>();
        var dxfMap = new Dictionary<int, int>();
        if (!srcPkg.XmlParts.TryGetValue(StylesPartPath, out XDocument? srcDoc) || srcDoc.Root is null)
            return (xfMap, dxfMap);

        XElement srcRoot = srcDoc.Root;
        Dictionary<int, int> numFmtMap = MergeNumFmts(srcRoot);
        Dictionary<int, int> fontMap = MergeIndexedSection(srcRoot.Element(S + "fonts"), "font", _fonts, _fontKeys, ref _fontCount);
        Dictionary<int, int> fillMap = MergeIndexedSection(srcRoot.Element(S + "fills"), "fill", _fills, _fillKeys, ref _fillCount);
        Dictionary<int, int> borderMap = MergeIndexedSection(srcRoot.Element(S + "borders"), "border", _borders, _borderKeys, ref _borderCount);

        XElement? srcXfs = srcRoot.Element(S + "cellXfs");
        if (srcXfs is not null)
        {
            int idx = 0;
            foreach (XElement srcXf in srcXfs.Elements(S + "xf"))
            {
                var cloned = new XElement(srcXf);
                MergePackageHelpers.RemapIntAttribute(cloned, "numFmtId", numFmtMap);
                MergePackageHelpers.RemapIntAttribute(cloned, "fontId", fontMap);
                MergePackageHelpers.RemapIntAttribute(cloned, "fillId", fillMap);
                MergePackageHelpers.RemapIntAttribute(cloned, "borderId", borderMap);
                if (cloned.Attribute("xfId") is not null) cloned.SetAttributeValue("xfId", "0");

                string key = MergePackageHelpers.CanonicalXmlKey(cloned);
                if (_xfKeys.TryGetValue(key, out int existingIdx)) xfMap[idx] = existingIdx;
                else
                {
                    _cellXfs.Add(cloned);
                    _xfKeys[key] = _xfCount;
                    xfMap[idx] = _xfCount++;
                }
                idx++;
            }

            _cellXfs.SetAttributeValue("count", _xfCount.ToString(CultureInfo.InvariantCulture));
        }

        XElement? srcDxfs = srcRoot.Element(S + "dxfs");
        if (srcDxfs is not null && srcDxfs.Elements(S + "dxf").Any())
        {
            if (_dxfs is null)
            {
                _dxfs = new XElement(S + "dxfs", new XAttribute("count", "0"));
                TemplateXmlHelpers.InsertElementInSchemaOrder(_root, _dxfs, StyleSheetChildOrder);
            }
            dxfMap = MergeIndexedSection(srcDxfs, "dxf", _dxfs, _dxfKeys, ref _dxfCount);
        }

        return (xfMap, dxfMap);
    }

    private XElement GetOrCreateSection(string sectionName, ref int count, string itemName, Dictionary<string, int> keys)
    {
        XElement? section = _root.Element(S + sectionName);
        if (section is null)
        {
            section = new XElement(S + sectionName, new XAttribute("count", "0"));
            TemplateXmlHelpers.InsertElementInSchemaOrder(_root, section, StyleSheetChildOrder);
            return section;
        }

        foreach (XElement item in section.Elements(S + itemName))
            keys.TryAdd(MergePackageHelpers.CanonicalXmlKey(item), count++);
        return section;
    }

    private Dictionary<int, int> MergeNumFmts(XElement srcRoot)
    {
        var map = new Dictionary<int, int>();
        XElement? srcNumFmts = srcRoot.Element(S + "numFmts");
        if (srcNumFmts is null) return map;

        foreach (XElement nf in srcNumFmts.Elements(S + "numFmt"))
        {
            string? code = (string?)nf.Attribute("formatCode");
            if (string.IsNullOrEmpty(code) ||
                !int.TryParse((string?)nf.Attribute("numFmtId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int srcId))
                continue;

            if (_numFmtCodeToId.TryGetValue(code, out int existingId)) { map[srcId] = existingId; continue; }
            if (_numFmts is null)
            {
                _numFmts = new XElement(S + "numFmts", new XAttribute("count", "0"));
                TemplateXmlHelpers.InsertElementInSchemaOrder(_root, _numFmts, StyleSheetChildOrder);
            }

            int newId = ++_maxCustomNumFmtId;
            _numFmtCodeToId[code] = newId;
            map[srcId] = newId;
            _numFmts.Add(new XElement(S + "numFmt",
                new XAttribute("numFmtId", newId.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("formatCode", code)));
        }

        _numFmts?.SetAttributeValue("count", _numFmts.Elements(S + "numFmt").Count().ToString(CultureInfo.InvariantCulture));
        return map;
    }

    private static Dictionary<int, int> MergeIndexedSection(
        XElement? srcSection, string itemName, XElement destSection, Dictionary<string, int> destKeys, ref int destCount)
    {
        var map = new Dictionary<int, int>();
        if (srcSection is null) return map;
        int idx = 0;
        foreach (XElement item in srcSection.Elements(S + itemName))
        {
            string key = MergePackageHelpers.CanonicalXmlKey(item);
            if (destKeys.TryGetValue(key, out int existingIdx)) map[idx] = existingIdx;
            else
            {
                destSection.Add(new XElement(item));
                destKeys[key] = destCount;
                map[idx] = destCount++;
            }
            idx++;
        }

        destSection.SetAttributeValue("count", destCount.ToString(CultureInfo.InvariantCulture));
        return map;
    }
}
