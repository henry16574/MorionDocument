using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Charts;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Templates;

public sealed partial class WorkbookTemplateEditor
{
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Cx = ExtendedChartXmlWriter.ChartExNamespace;

    /// <summary>
    /// Adds an Office 2010+ Sparkline group (<c>x14:sparklineGroups</c>) to <paramref name="sheetName"/>.
    /// </summary>
    public WorkbookTemplateEditor AddSparklineGroup(string sheetName, Action<ExcelSparklineGroupOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var opts = new ExcelSparklineGroupOptions();
        configure(opts);
        return AddSparklineGroup(sheetName, opts);
    }

    /// <summary>
    /// Adds a preconfigured Office 2010+ Sparkline group to <paramref name="sheetName"/>.
    /// </summary>
    public WorkbookTemplateEditor AddSparklineGroup(string sheetName, ExcelSparklineGroupOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Items.Count == 0)
        {
            throw new ArgumentException("Sparkline group must contain at least one sparkline item.", nameof(options));
        }

        XElement wsRoot = ResolveWorksheetDocument(sheetName).Root
            ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        XElement? extLst = wsRoot.Element(S + "extLst");
        if (extLst is null)
        {
            extLst = new XElement(S + "extLst");
            TemplateXmlHelpers.InsertElementInSchemaOrder(wsRoot, extLst, WorksheetChildOrder);
        }

        XElement? builtExt = SpreadsheetSparklinesAndSlicersXmlWriter.BuildSparklineGroupsExt([options], S);
        if (builtExt is null) return this;

        XElement? newGroup = builtExt.Descendants().FirstOrDefault(e => e.Name.LocalName == "sparklineGroup");
        if (newGroup is null) return this;

        XElement? existingExt = extLst.Elements(S + "ext")
            .FirstOrDefault(e => string.Equals((string?)e.Attribute("uri"), SpreadsheetSparklinesAndSlicersXmlWriter.SparklineGroupsExtUri, StringComparison.OrdinalIgnoreCase));
        if (existingExt is not null)
        {
            XElement? groupsEl = existingExt.Elements().FirstOrDefault(e => e.Name.LocalName == "sparklineGroups");
            if (groupsEl is not null)
            {
                groupsEl.Add(new XElement(newGroup));
                return this;
            }
        }

        extLst.Add(builtExt);
        return this;
    }

    /// <summary>
    /// Removes all <c>x14:sparklineGroups</c> extensions from <paramref name="sheetName"/>.
    /// </summary>
    public WorkbookTemplateEditor RemoveSparklineGroups(string sheetName)
    {
        XElement wsRoot = ResolveWorksheetDocument(sheetName).Root
            ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        XElement? extLst = wsRoot.Element(S + "extLst");
        if (extLst is null) return this;

        extLst.Elements(S + "ext")
            .Where(e => string.Equals((string?)e.Attribute("uri"), SpreadsheetSparklinesAndSlicersXmlWriter.SparklineGroupsExtUri, StringComparison.OrdinalIgnoreCase))
            .Remove();
        if (!extLst.HasElements) extLst.Remove();
        return this;
    }

    /// <summary>Adds or updates a typed custom file property in <c>docProps/custom.xml</c>.</summary>
    public WorkbookTemplateEditor SetCustomProperty(DocumentCustomProperty property)
    {
        ArgumentNullException.ThrowIfNull(property);
        var props = LoadExistingCustomProperties();
        int idx = props.FindIndex(p => string.Equals(p.Name, property.Name, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0) props[idx] = property;
        else props.Add(property);

        PersistCustomProperties(props);
        return this;
    }

    /// <summary>Adds or updates a string custom file property in <c>docProps/custom.xml</c>.</summary>
    public WorkbookTemplateEditor SetCustomProperty(string name, string value) =>
        SetCustomProperty(new DocumentCustomProperty(name, value));

    /// <summary>Adds or updates a 32-bit integer custom file property in <c>docProps/custom.xml</c>.</summary>
    public WorkbookTemplateEditor SetCustomProperty(string name, int value) =>
        SetCustomProperty(new DocumentCustomProperty(name, value));

    /// <summary>Adds or updates a double custom file property in <c>docProps/custom.xml</c>.</summary>
    public WorkbookTemplateEditor SetCustomProperty(string name, double value) =>
        SetCustomProperty(new DocumentCustomProperty(name, value));

    /// <summary>Adds or updates a boolean custom file property in <c>docProps/custom.xml</c>.</summary>
    public WorkbookTemplateEditor SetCustomProperty(string name, bool value) =>
        SetCustomProperty(new DocumentCustomProperty(name, value));

    /// <summary>Adds or updates a UTC timestamp custom file property in <c>docProps/custom.xml</c>.</summary>
    public WorkbookTemplateEditor SetCustomProperty(string name, DateTime value) =>
        SetCustomProperty(new DocumentCustomProperty(name, value));

    /// <summary>Removes a custom file property by name from <c>docProps/custom.xml</c>, if present.</summary>
    public WorkbookTemplateEditor RemoveCustomProperty(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!_package.XmlParts.ContainsKey(OoxmlCustomPropertiesCodec.CustomPropertiesPartPath))
        {
            return this;
        }

        List<DocumentCustomProperty> props = LoadExistingCustomProperties();
        int removed = props.RemoveAll(p => string.Equals(p.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
        if (removed > 0)
        {
            PersistCustomProperties(props);
        }
        return this;
    }

    /// <summary>Updates extended application properties in <c>docProps/app.xml</c> (Company, Manager, Template, HyperlinkBase, etc.).</summary>
    public WorkbookTemplateEditor SetExtendedProperties(Action<DocumentMetadata> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        DocumentMetadata meta = LoadExistingExtendedMetadata();
        configure(meta);
        PersistExtendedProperties(meta);
        return this;
    }

    /// <summary>Adds a DrawingML AutoShape or text box (<c>xdr:sp</c>) to <paramref name="sheetName"/>.</summary>
    public WorkbookTemplateEditor AddShape(string sheetName, Action<SpreadsheetShapeOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var opts = new SpreadsheetShapeOptions();
        configure(opts);
        return AddShape(sheetName, opts);
    }

    /// <summary>Adds a preconfigured DrawingML AutoShape or text box (<c>xdr:sp</c>) to <paramref name="sheetName"/>.</summary>
    public WorkbookTemplateEditor AddShape(string sheetName, SpreadsheetShapeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        string sheetPart = ResolveWorksheetPartPath(sheetName);
        (string _, XDocument drawingDoc) = EnsureWorksheetDrawingPart(sheetPart);
        uint nextId = FindNextDrawingShapeId(drawingDoc.Root!);
        XElement sp = SpreadsheetDrawingsXmlWriter.BuildShapeElement(options, ref nextId, inGroup: false, Xdr, A);
        drawingDoc.Root!.Add(SpreadsheetDrawingsXmlWriter.WrapInAnchor(options.Anchor, sp, Xdr));
        return this;
    }

    /// <summary>Adds a DrawingML connector line or arrow (<c>xdr:cxnSp</c>) to <paramref name="sheetName"/>.</summary>
    public WorkbookTemplateEditor AddConnector(string sheetName, Action<SpreadsheetConnectorOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var opts = new SpreadsheetConnectorOptions();
        configure(opts);
        return AddConnector(sheetName, opts);
    }

    /// <summary>Adds a preconfigured DrawingML connector line or arrow (<c>xdr:cxnSp</c>) to <paramref name="sheetName"/>.</summary>
    public WorkbookTemplateEditor AddConnector(string sheetName, SpreadsheetConnectorOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        string sheetPart = ResolveWorksheetPartPath(sheetName);
        (string _, XDocument drawingDoc) = EnsureWorksheetDrawingPart(sheetPart);
        uint nextId = FindNextDrawingShapeId(drawingDoc.Root!);
        XElement cxn = SpreadsheetDrawingsXmlWriter.BuildConnectorElement(options, ref nextId, inGroup: false, Xdr, A);
        drawingDoc.Root!.Add(SpreadsheetDrawingsXmlWriter.WrapInAnchor(options.Anchor, cxn, Xdr));
        return this;
    }

    /// <summary>
    /// Adds an Office 2016+ extended chart (<c>cx:*</c>) to <paramref name="sheetName"/> anchored between
    /// <paramref name="fromCell"/> and <paramref name="toCell"/>.
    /// </summary>
    public WorkbookTemplateEditor AddExtendedChart(
        string sheetName,
        ExtendedChartModel model,
        string fromCell = "E2",
        string toCell = "L16",
        string? name = null) =>
        AddExtendedChart(sheetName, model, SpreadsheetDrawingAnchor.TwoCell(fromCell, toCell), name);

    /// <summary>
    /// Adds an Office 2016+ extended chart (<c>cx:*</c>) to <paramref name="sheetName"/> using an explicit anchor.
    /// </summary>
    public WorkbookTemplateEditor AddExtendedChart(
        string sheetName,
        ExtendedChartModel model,
        SpreadsheetDrawingAnchor anchor,
        string? name = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(anchor);

        string sheetPart = ResolveWorksheetPartPath(sheetName);
        (string drawingPart, XDocument drawingDoc) = EnsureWorksheetDrawingPart(sheetPart);

        int chartExNum = FindNextUnusedPartNumber("xl/charts/chartEx", ".xml");
        string chartExPart = $"xl/charts/chartEx{chartExNum.ToString(CultureInfo.InvariantCulture)}.xml";
        string chartExXml = ExtendedChartXmlWriter.BuildChartExXml(model);
        using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(chartExXml), writable: false))
        {
            _package.XmlParts[chartExPart] = OoxmlXmlSecurity.LoadSecureXDocument(ms);
        }
        _package.SetOverrideContentType(chartExPart, ExtendedChartXmlWriter.ChartExContentType);

        string rid = _package.AddRelationship(
            drawingPart,
            ExtendedChartXmlWriter.ChartExRelType,
            $"../charts/chartEx{chartExNum.ToString(CultureInfo.InvariantCulture)}.xml");

        uint nextId = FindNextDrawingShapeId(drawingDoc.Root!);
        string displayName = OoxmlXmlSecurity.StripInvalidXmlChars(
            string.IsNullOrWhiteSpace(name) ? $"ExtendedChart {chartExNum.ToString(CultureInfo.InvariantCulture)}" : name.Trim());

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
                    new XAttribute("uri", ExtendedChartXmlWriter.ChartExNamespace),
                    new XElement(Cx + "chart",
                        new XAttribute(XNamespace.Xmlns + "cx", ExtendedChartXmlWriter.ChartExNamespace),
                        new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName),
                        new XAttribute(R + "id", rid)))));

        drawingDoc.Root!.Add(SpreadsheetDrawingsXmlWriter.WrapInAnchor(anchor, frame, Xdr));
        return this;
    }

    /// <summary>Adds an external workbook link (<c>xl/externalLinks/externalLink*.xml</c>) to this workbook.</summary>
    public WorkbookTemplateEditor AddExternalLink(Action<ExcelExternalLinkOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var opts = new ExcelExternalLinkOptions();
        configure(opts);
        return AddExternalLink(opts);
    }

    /// <summary>Adds a preconfigured external workbook link to this workbook.</summary>
    public WorkbookTemplateEditor AddExternalLink(ExcelExternalLinkOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.TargetPath);

        int num = FindNextUnusedPartNumber("xl/externalLinks/externalLink", ".xml");
        string linkPart = $"xl/externalLinks/externalLink{num.ToString(CultureInfo.InvariantCulture)}.xml";
        string pathRid = _package.AddRelationship(
            linkPart,
            SpreadsheetExternalDataXmlWriter.RelExternalLinkPath,
            OoxmlXmlSecurity.StripInvalidXmlChars(options.TargetPath.Trim()),
            isExternal: true);
        _package.XmlParts[linkPart] = SpreadsheetExternalDataXmlWriter.BuildExternalLinkXml(options, pathRid, S, R);
        _package.SetOverrideContentType(linkPart, SpreadsheetExternalDataXmlWriter.CtExternalLink);

        string wbRid = _package.AddRelationship(
            MainPartPath,
            SpreadsheetExternalDataXmlWriter.RelExternalLink,
            $"externalLinks/externalLink{num.ToString(CultureInfo.InvariantCulture)}.xml");

        XElement wbRoot = _package.GetRequiredXml(MainPartPath).Root
            ?? throw new InvalidDataException("xl/workbook.xml is missing root element.");
        XElement? extRefs = wbRoot.Element(S + "externalReferences");
        if (extRefs is null)
        {
            extRefs = new XElement(S + "externalReferences");
            TemplateXmlHelpers.InsertElementInSchemaOrder(wbRoot, extRefs, WorkbookChildOrder);
        }
        extRefs.Add(new XElement(S + "externalReference", new XAttribute(R + "id", wbRid)));
        return this;
    }

    /// <summary>Adds an external workbook data connection (<c>xl/connections.xml</c>).</summary>
    public WorkbookTemplateEditor AddConnection(Action<ExcelConnectionOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var opts = new ExcelConnectionOptions();
        configure(opts);
        return AddConnection(opts);
    }

    /// <summary>Adds a preconfigured external workbook data connection (<c>xl/connections.xml</c>).</summary>
    public WorkbookTemplateEditor AddConnection(ExcelConnectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        const string connPart = "xl/connections.xml";

        if (!_package.XmlParts.TryGetValue(connPart, out XDocument? connDoc) || connDoc.Root is null)
        {
            connDoc = new XDocument(
                new XDeclaration("1.0", "utf-8", "yes"),
                new XElement(S + "connections", new XAttribute(XNamespace.Xmlns + "x", S.NamespaceName)));
            _package.XmlParts[connPart] = connDoc;
            _package.SetOverrideContentType(connPart, SpreadsheetExternalDataXmlWriter.CtConnections);
            EnsureWorkbookRelationshipExists(SpreadsheetExternalDataXmlWriter.RelConnections, "connections.xml");
        }

        int maxId = 0;
        foreach (XElement c in connDoc.Root!.Elements(S + "connection"))
        {
            int existing = ParseIntAttr(c, "id", 0);
            if (existing > maxId) maxId = existing;
        }

        int resolvedId = options.Id > 0 ? options.Id : maxId + 1;
        connDoc.Root.Add(SpreadsheetExternalDataXmlWriter.BuildConnectionElement(options, resolvedId, S));
        return this;
    }

    private List<DocumentCustomProperty> LoadExistingCustomProperties()
    {
        if (_package.XmlParts.TryGetValue(OoxmlCustomPropertiesCodec.CustomPropertiesPartPath, out XDocument? doc))
        {
            return new List<DocumentCustomProperty>(OoxmlCustomPropertiesCodec.ReadCustomProperties(doc));
        }
        return new List<DocumentCustomProperty>();
    }

    private void PersistCustomProperties(List<DocumentCustomProperty> properties)
    {
        const string part = OoxmlCustomPropertiesCodec.CustomPropertiesPartPath;
        if (properties.Count == 0)
        {
            _package.XmlParts.Remove(part);
            _package.RemoveOverrideContentType(part);
            RemoveRootRelationshipByType(OoxmlCustomPropertiesCodec.CustomPropertiesRelationshipType);
            return;
        }

        _package.XmlParts[part] = OoxmlCustomPropertiesCodec.WriteCustomPropertiesXml(properties);
        _package.SetOverrideContentType(part, OoxmlCustomPropertiesCodec.CustomPropertiesContentType);
        EnsureRootRelationshipExists(OoxmlCustomPropertiesCodec.CustomPropertiesRelationshipType, part);
    }

    private DocumentMetadata LoadExistingExtendedMetadata()
    {
        var meta = new DocumentMetadata();
        if (_package.XmlParts.TryGetValue(OoxmlCustomPropertiesCodec.ExtendedPropertiesPartPath, out XDocument? appDoc))
        {
            DocumentExtendedProperties existing = OoxmlCustomPropertiesCodec.ReadExtendedProperties(appDoc);
            meta.Application = existing.Application;
            meta.AppVersion = existing.AppVersion;
            meta.Company = existing.Company;
            meta.Manager = existing.Manager;
            meta.Template = existing.Template;
            meta.HyperlinkBase = existing.HyperlinkBase;
            meta.DocSecurity = existing.DocSecurity;
        }
        return meta;
    }

    private void PersistExtendedProperties(DocumentMetadata meta)
    {
        const string part = OoxmlCustomPropertiesCodec.ExtendedPropertiesPartPath;
        _package.XmlParts[part] = OoxmlCustomPropertiesCodec.WriteExtendedPropertiesXml(meta);
        _package.SetOverrideContentType(part, OoxmlCustomPropertiesCodec.ExtendedPropertiesContentType);
        EnsureRootRelationshipExists(OoxmlCustomPropertiesCodec.ExtendedPropertiesRelationshipType, part);
    }

    private void EnsureRootRelationshipExists(string relType, string target)
    {
        XDocument rootRels = _package.GetOrCreateRels(string.Empty);
        bool exists = rootRels.Descendants().Any(e =>
            e.Name.LocalName == "Relationship" &&
            string.Equals((string?)e.Attribute("Type"), relType, StringComparison.OrdinalIgnoreCase));
        if (!exists)
        {
            _package.AddRelationship(string.Empty, relType, target);
        }
    }

    private void RemoveRootRelationshipByType(string relType)
    {
        if (!_package.XmlParts.TryGetValue("_rels/.rels", out XDocument? rootRels) || rootRels.Root is null) return;
        rootRels.Root.Elements()
            .Where(e => e.Name.LocalName == "Relationship" &&
                        string.Equals((string?)e.Attribute("Type"), relType, StringComparison.OrdinalIgnoreCase))
            .Remove();
    }

    private void EnsureWorkbookRelationshipExists(string relType, string target)
    {
        XDocument wbRels = _package.GetOrCreateRels(MainPartPath);
        bool exists = wbRels.Descendants().Any(e =>
            e.Name.LocalName == "Relationship" &&
            string.Equals((string?)e.Attribute("Type"), relType, StringComparison.OrdinalIgnoreCase));
        if (!exists)
        {
            _package.AddRelationship(MainPartPath, relType, target);
        }
    }

    private (string DrawingPart, XDocument DrawingDoc) EnsureWorksheetDrawingPart(string sheetPart)
    {
        string? existing = FindLinkedSheetPartByRelSuffix(sheetPart, "/drawing");
        if (existing is not null && _package.XmlParts.TryGetValue(existing, out XDocument? existingDoc) && existingDoc.Root is not null)
        {
            return (existing, existingDoc);
        }

        int drawNum = FindNextUnusedPartNumber("xl/drawings/drawing", ".xml");
        string drawingPart = $"xl/drawings/drawing{drawNum.ToString(CultureInfo.InvariantCulture)}.xml";
        var drawDoc = new XDocument(
            new XDeclaration("1.0", "utf-8", "yes"),
            new XElement(Xdr + "wsDr",
                new XAttribute(XNamespace.Xmlns + "xdr", Xdr.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
                new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName)));

        _package.XmlParts[drawingPart] = drawDoc;
        _package.SetOverrideContentType(drawingPart, DrawingContentType);
        string rid = _package.AddRelationship(sheetPart, RelDrawing, $"../drawings/drawing{drawNum.ToString(CultureInfo.InvariantCulture)}.xml");

        XElement wsRoot = _package.GetRequiredXml(sheetPart).Root
            ?? throw new InvalidDataException("Worksheet XML is missing root element.");
        wsRoot.Element(S + "drawing")?.Remove();
        TemplateXmlHelpers.InsertElementInSchemaOrder(
            wsRoot,
            new XElement(S + "drawing", new XAttribute(R + "id", rid)),
            WorksheetChildOrder);

        return (drawingPart, drawDoc);
    }

    private static uint FindNextDrawingShapeId(XElement wsDr)
    {
        uint maxId = 1;
        foreach (XElement cNvPr in wsDr.Descendants().Where(e => e.Name.LocalName == "cNvPr"))
        {
            if (uint.TryParse((string?)cNvPr.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint id) &&
                id > maxId)
            {
                maxId = id;
            }
        }
        return maxId + 1;
    }
}
