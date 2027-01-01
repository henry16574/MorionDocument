using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Charts;
using Morion.Document.Core;
using Morion.Document.Diagrams;
using Morion.Document.Styling;

namespace Morion.Document.Word;

internal static partial class WordCompanionPartsXmlWriter
{
    private static readonly XNamespace W = WordStylesWriter.W;
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace W14 = "http://schemas.microsoft.com/office/word/2010/wordml";
    private static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    private static readonly XNamespace Dgm = "http://schemas.openxmlformats.org/drawingml/2006/diagram";
    private static readonly XNamespace Cx = ExtendedChartXmlWriter.ChartExNamespace;
    private static readonly XNamespace T = "http://schemas.microsoft.com/office/tasks/2019/documenttasks";
    private static readonly XNamespace Cppr = "http://schemas.microsoft.com/office/2006/coverPageProps";

    internal const string GlossaryContentType =
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document.glossary+xml";
    internal const string RelGlossary =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/glossaryDocument";

    internal const string DocumentTasksContentType =
        "application/vnd.ms-office.documenttasks+xml";
    internal const string RelDocumentTasks =
        "http://schemas.microsoft.com/office/2019/05/relationships/documenttasks";

    internal const string WebSettingsContentType =
        "application/vnd.openxmlformats-officedocument.wordprocessingml.webSettings+xml";
    internal const string RelWebSettings =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/webSettings";

    internal const string StylesWithEffectsContentType =
        "application/vnd.ms-word.stylesWithEffects+xml";
    internal const string RelStylesWithEffects =
        "http://schemas.microsoft.com/office/2007/relationships/stylesWithEffects";

    internal const string PrinterSettingsContentType =
        "application/vnd.openxmlformats-officedocument.wordprocessingml.printerSettings";
    internal const string RelPrinterSettings =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/printerSettings";

    internal const string MailMergeRecipientDataContentType =
        "application/vnd.openxmlformats-officedocument.wordprocessingml.mailMergeRecipientData+xml";
    internal const string RelMailMergeRecipientData =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/recipientData";

    internal const string ObfuscatedFontContentType =
        "application/vnd.openxmlformats-officedocument.obfuscatedFont";
    internal const string RelFont =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/font";

    internal const string CoverPagePropsNamespace =
        "http://schemas.microsoft.com/office/2006/coverPageProps";
    internal const string CoverPagePropsStoreItemId =
        "{55AF091B-3C7A-41E3-B477-F2FDAA23CFDA}";

    internal const string SmartTagChoiceNamespace =
        "urn:schemas-microsoft-com:office:smarttags";

    private static readonly string[] CoverPageSchemaUris = [CoverPagePropsNamespace];
    private static readonly string[] FontEmbedSlotNames = ["embedRegular", "embedBold", "embedItalic", "embedBoldItalic"];

    public static void EmitCompanionOptionalParts(WordBuildContext ctx)
    {
        WordDocumentBuilder doc = ctx.Document;
        OpcPackageWriter pkg = ctx.Package;

        if (doc.GlossaryEntries.Count > 0)
        {
            pkg.AddXmlPart("word/glossary/document.xml", BuildGlossaryDocumentXml(doc), GlossaryContentType);
            pkg.AddRelationship("word/document.xml", RelGlossary, "glossary/document.xml");
        }

        if (doc.DocumentTasks.Count > 0)
        {
            pkg.AddXmlPart("word/tasks.xml", BuildDocumentTasksXml(doc), DocumentTasksContentType);
            pkg.AddRelationship("word/document.xml", RelDocumentTasks, "tasks.xml");
        }

        if (doc.WebSettingsOptions is { } webSettings)
        {
            pkg.AddXmlPart("word/webSettings.xml", BuildWebSettingsXml(webSettings), WebSettingsContentType);
            pkg.AddRelationship("word/document.xml", RelWebSettings, "webSettings.xml");
        }

        if (doc.EmitStylesWithEffectsPart)
        {
            pkg.AddXmlPart("word/stylesWithEffects.xml", BuildStylesWithEffectsXml(doc), StylesWithEffectsContentType);
            pkg.AddRelationship("word/document.xml", RelStylesWithEffects, "stylesWithEffects.xml");
        }

        if (doc.ThumbnailImageBytes is { Length: > 0 } thumbBytes)
        {
            string thumbPath = OoxmlThumbnailCodec.ResolveThumbnailPartPath(thumbBytes, out string thumbContentType);
            string ext = Path.GetExtension(thumbPath).TrimStart('.');
            pkg.AddBinaryPart(thumbPath, thumbBytes, ext, thumbContentType);
            pkg.AddTrustedRelationship("_rels/.rels", OoxmlThumbnailCodec.ThumbnailRelType, thumbPath);
        }
    }

    public static string? EmitSectionPrinterSettings(WordPageSetup ps, WordBuildContext ctx)
    {
        if (ps.PrinterSettingsBytes is not { Length: > 0 } bytes)
        {
            return null;
        }

        int n = ++ctx.PrinterSettingsCounter;
        string partPath = string.Create(CultureInfo.InvariantCulture, $"word/printerSettings/printerSettings{n}.bin");
        ctx.Package.AddBinaryPart(partPath, bytes);
        ctx.Package.AddOverrideContentType(partPath, PrinterSettingsContentType);
        return ctx.Package.AddRelationship(
            "word/document.xml",
            RelPrinterSettings,
            string.Create(CultureInfo.InvariantCulture, $"printerSettings/printerSettings{n}.bin"));
    }

    public static string EmitMailMergeRecipientDataPart(WordBuildContext ctx)
    {
        var root = new XElement(W + "recipients", new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName));
        IReadOnlyList<WordMailMergeRecipient> recipients = ctx.Document.MailMergeRecipients;
        for (int i = 0; i < recipients.Count; i++)
        {
            WordMailMergeRecipient r = recipients[i];
            root.Add(new XElement(W + "recipientData",
                new XElement(W + "active", new XAttribute(W + "val", r.Active ? "1" : "0")),
                new XElement(W + "column", new XAttribute(W + "val", r.ColumnIndex.ToString(CultureInfo.InvariantCulture))),
                new XElement(W + "uniqueTag", new XAttribute(W + "val", Convert.ToBase64String(r.UniqueTagBytes)))));
        }

        ctx.Package.AddXmlPart(
            "word/recipientData.xml",
            new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root),
            MailMergeRecipientDataContentType);
        return ctx.Package.AddRelationship("word/settings.xml", RelMailMergeRecipientData, "recipientData.xml");
    }

    public static void EmitObfuscatedFontsIntoFontTable(XElement fontsRoot, WordBuildContext ctx)
    {
        IReadOnlyList<WordEmbeddedFontEntry> embeddedFonts = ctx.Document.EmbeddedFonts;
        if (embeddedFonts.Count == 0)
        {
            return;
        }

        if (fontsRoot.Attribute(XNamespace.Xmlns + "r") is null)
        {
            fontsRoot.Add(new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName));
        }

        var fontElementsByName = new Dictionary<string, XElement>(StringComparer.OrdinalIgnoreCase);
        foreach (XElement fontEl in fontsRoot.Elements(W + "font"))
        {
            string? name = (string?)fontEl.Attribute(W + "name");
            if (!string.IsNullOrEmpty(name))
            {
                fontElementsByName[name] = fontEl;
            }
        }

        var grouped = new Dictionary<string, WordEmbeddedFontEntry?[]>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < embeddedFonts.Count; i++)
        {
            WordEmbeddedFontEntry entry = embeddedFonts[i];
            if (!grouped.TryGetValue(entry.FontName, out WordEmbeddedFontEntry?[]? slots))
            {
                slots = new WordEmbeddedFontEntry?[4];
                grouped[entry.FontName] = slots;
            }

            slots[(int)entry.Variant] = entry;

            if (!fontElementsByName.ContainsKey(entry.FontName))
            {
                var created = new XElement(W + "font",
                    new XAttribute(W + "name", OoxmlXmlSecurity.StripInvalidXmlChars(entry.FontName)),
                    new XElement(W + "charset", new XAttribute(W + "val", entry.CharsetHex.ToUpperInvariant())),
                    new XElement(W + "family", new XAttribute(W + "val", entry.Family)),
                    new XElement(W + "pitch", new XAttribute(W + "val", entry.Pitch)));
                fontsRoot.Add(created);
                fontElementsByName[entry.FontName] = created;
            }
        }

        foreach (KeyValuePair<string, WordEmbeddedFontEntry?[]> kvp in grouped)
        {
            XElement fontEl = fontElementsByName[kvp.Key];
            WordEmbeddedFontEntry?[] slots = kvp.Value;
            for (int s = 0; s < 4; s++)
            {
                WordEmbeddedFontEntry? entry = slots[s];
                if (entry is null)
                {
                    continue;
                }

                int fontNum = ++ctx.EmbeddedFontCounter;
                byte[] obfuscated = WordFontObfuscator.Obfuscate(entry.FontBytes, entry.FontKey);
                string fontPartPath = string.Create(CultureInfo.InvariantCulture, $"word/fonts/font{fontNum}.odttf");
                string fontTarget = string.Create(CultureInfo.InvariantCulture, $"fonts/font{fontNum}.odttf");

                ctx.Package.AddBinaryPart(fontPartPath, obfuscated, "odttf", ObfuscatedFontContentType);
                string rid = ctx.Package.AddRelationship("word/fontTable.xml", RelFont, fontTarget);

                var embedEl = new XElement(W + FontEmbedSlotNames[s],
                    new XAttribute(R + "id", rid),
                    new XAttribute(W + "fontKey", WordFontObfuscator.FormatFontKey(entry.FontKey)));
                if (entry.Subsetted)
                {
                    embedEl.Add(new XAttribute(W + "subsetted", "1"));
                }

                fontEl.Add(embedEl);
            }
        }
    }

    public static WordCustomXmlPartModel BuildCoverPagePropertiesCustomXmlPart(WordCoverPageProperties props)
    {
        var root = new XElement(Cppr + "CoverPageProperties",
            new XAttribute(XNamespace.Xmlns + "cppr", CoverPagePropsNamespace));

        AddOptionalCoverProp(root, "PublishDate", props.PublishDate);
        AddOptionalCoverProp(root, "Abstract", props.Abstract);
        AddOptionalCoverProp(root, "CompanyAddress", props.CompanyAddress);
        AddOptionalCoverProp(root, "CompanyPhone", props.CompanyPhone);
        AddOptionalCoverProp(root, "CompanyFax", props.CompanyFax);
        AddOptionalCoverProp(root, "CompanyEmail", props.CompanyEmail);

        string xml = new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root)
            .ToString(SaveOptions.DisableFormatting);
        return new WordCustomXmlPartModel(CoverPagePropsStoreItemId, xml, CoverPageSchemaUris);
    }

    public static void AppendSmartTagRun(
        XElement pElem,
        WordRunBuilder run,
        bool defaultBold,
        string? defaultColorHex,
        double? defaultFontSizePt)
    {
        WordSmartTagDefinition? def = run.SmartTagDefinition;
        XElement textRun = WordXmlWriter.BuildTextRun(run, defaultBold, defaultColorHex, defaultFontSizePt);
        if (def is null)
        {
            pElem.Add(textRun);
            return;
        }

        var smartTag = new XElement(W + "smartTag",
            new XAttribute(W + "uri", OoxmlXmlSecurity.StripInvalidXmlChars(def.Uri)),
            new XAttribute(W + "element", OoxmlXmlSecurity.StripInvalidXmlChars(def.Element)));

        if (def.Attributes.Count > 0)
        {
            var pr = new XElement(W + "smartTagPr");
            for (int i = 0; i < def.Attributes.Count; i++)
            {
                WordSmartTagProperty attr = def.Attributes[i];
                var attrEl = new XElement(W + "attr",
                    new XAttribute(W + "name", OoxmlXmlSecurity.StripInvalidXmlChars(attr.Name)),
                    new XAttribute(W + "val", OoxmlXmlSecurity.StripInvalidXmlChars(attr.Value)));
                if (!string.IsNullOrWhiteSpace(attr.Uri))
                {
                    attrEl.Add(new XAttribute(W + "uri", OoxmlXmlSecurity.StripInvalidXmlChars(attr.Uri)));
                }

                pr.Add(attrEl);
            }

            smartTag.Add(pr);
        }

        smartTag.Add(new XElement(textRun));

        pElem.Add(new XElement(Mc + "AlternateContent",
            new XAttribute(XNamespace.Xmlns + "mc", Mc.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "mst", SmartTagChoiceNamespace),
            new XElement(Mc + "Choice",
                new XAttribute("Requires", "mst"),
                smartTag),
            new XElement(Mc + "Fallback", textRun)));
    }

    public static void AppendSmartArtBlock(XElement body, WordSmartArtBlock sb, WordBuildContext ctx)
    {
        int n = ++ctx.DiagramCounter;
        SmartArtPackageParts parts = SmartArtXmlCodec.BuildParts(sb.Diagram);

        string dataPart = string.Create(CultureInfo.InvariantCulture, $"word/diagrams/data{n}.xml");
        string layoutPart = string.Create(CultureInfo.InvariantCulture, $"word/diagrams/layout{n}.xml");
        string colorsPart = string.Create(CultureInfo.InvariantCulture, $"word/diagrams/colors{n}.xml");
        string stylePart = string.Create(CultureInfo.InvariantCulture, $"word/diagrams/quickStyle{n}.xml");
        string drawingPart = string.Create(CultureInfo.InvariantCulture, $"word/diagrams/drawing{n}.xml");

        ctx.Package.AddXmlPart(dataPart, XDocument.Parse(parts.DataXml), SmartArtXmlCodec.DataContentType);
        ctx.Package.AddXmlPart(layoutPart, XDocument.Parse(parts.LayoutXml), SmartArtXmlCodec.LayoutContentType);
        ctx.Package.AddXmlPart(colorsPart, XDocument.Parse(parts.ColorsXml), SmartArtXmlCodec.ColorsContentType);
        ctx.Package.AddXmlPart(stylePart, XDocument.Parse(parts.QuickStyleXml), SmartArtXmlCodec.QuickStyleContentType);
        ctx.Package.AddXmlPart(drawingPart, XDocument.Parse(parts.DrawingXml), SmartArtXmlCodec.DrawingContentType);

        string dmRid = ctx.AddRelationshipOnCurrentPart(SmartArtXmlCodec.DataRelType, string.Create(CultureInfo.InvariantCulture, $"diagrams/data{n}.xml"));
        string loRid = ctx.AddRelationshipOnCurrentPart(SmartArtXmlCodec.LayoutRelType, string.Create(CultureInfo.InvariantCulture, $"diagrams/layout{n}.xml"));
        string csRid = ctx.AddRelationshipOnCurrentPart(SmartArtXmlCodec.ColorsRelType, string.Create(CultureInfo.InvariantCulture, $"diagrams/colors{n}.xml"));
        string qsRid = ctx.AddRelationshipOnCurrentPart(SmartArtXmlCodec.QuickStyleRelType, string.Create(CultureInfo.InvariantCulture, $"diagrams/quickStyle{n}.xml"));
        _ = ctx.AddRelationshipOnCurrentPart(SmartArtXmlCodec.DrawingRelType, string.Create(CultureInfo.InvariantCulture, $"diagrams/drawing{n}.xml"));

        uint docPrId = ctx.DocPrId++;
        string idStr = docPrId.ToString(CultureInfo.InvariantCulture);
        string cxStr = Math.Max(91440L, OoxmlUnits.InchesToEmu(sb.WidthInches)).ToString(CultureInfo.InvariantCulture);
        string cyStr = Math.Max(91440L, OoxmlUnits.InchesToEmu(sb.HeightInches)).ToString(CultureInfo.InvariantCulture);
        string jc = FormatAlignmentJc(sb.Alignment);

        var drawing = new XElement(W + "drawing",
            new XElement(Wp + "inline",
                new XAttribute("distT", "0"),
                new XAttribute("distB", "0"),
                new XAttribute("distL", "0"),
                new XAttribute("distR", "0"),
                new XElement(Wp + "extent", new XAttribute("cx", cxStr), new XAttribute("cy", cyStr)),
                new XElement(Wp + "effectExtent", new XAttribute("l", "0"), new XAttribute("t", "0"), new XAttribute("r", "0"), new XAttribute("b", "0")),
                new XElement(Wp + "docPr", new XAttribute("id", idStr), new XAttribute("name", string.Create(CultureInfo.InvariantCulture, $"Diagram {n}"))),
                new XElement(Wp + "cNvGraphicFramePr",
                    new XElement(A + "graphicFrameLocks", new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName))),
                new XElement(A + "graphic",
                    new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
                    new XElement(A + "graphicData",
                        new XAttribute("uri", Dgm.NamespaceName),
                        new XElement(Dgm + "relIds",
                            new XAttribute(XNamespace.Xmlns + "dgm", Dgm.NamespaceName),
                            new XAttribute(R + "dm", dmRid),
                            new XAttribute(R + "lo", loRid),
                            new XAttribute(R + "qs", qsRid),
                            new XAttribute(R + "cs", csRid))))));

        body.Add(new XElement(W + "p",
            new XElement(W + "pPr",
                new XElement(W + "spacing", new XAttribute(W + "before", "80"), new XAttribute(W + "after", "80")),
                new XElement(W + "jc", new XAttribute(W + "val", jc))),
            new XElement(W + "r", drawing)));

        AppendOptionalCaptionParagraph(body, sb.Caption, sb.Alignment, ctx);
    }

    public static void AppendExtendedChartBlock(XElement body, WordExtendedChartBlock cb, WordBuildContext ctx)
    {
        int n = ++ctx.ExtendedChartCounter;
        string chartExPart = string.Create(CultureInfo.InvariantCulture, $"word/charts/chartEx{n}.xml");
        string xml = ExtendedChartXmlWriter.BuildChartExXml(cb.Chart);
        ctx.Package.AddXmlPart(chartExPart, XDocument.Parse(xml), ExtendedChartXmlWriter.ChartExContentType);

        string currentPart = string.IsNullOrEmpty(ctx.CurrentPartPath) ? "word/document.xml" : ctx.CurrentPartPath;
        string sourceDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(Templates.TemplatePackage.BuildRelsPath(currentPart));
        string relTarget = Templates.TemplatePackage.BuildRelativeTarget(sourceDir, chartExPart);
        string chartExRid = ctx.AddRelationshipOnCurrentPart(ExtendedChartXmlWriter.ChartExRelType, relTarget);

        uint docPrId = ctx.DocPrId++;
        string idStr = docPrId.ToString(CultureInfo.InvariantCulture);
        string cxStr = Math.Max(91440L, OoxmlUnits.InchesToEmu(cb.WidthInches)).ToString(CultureInfo.InvariantCulture);
        string cyStr = Math.Max(91440L, OoxmlUnits.InchesToEmu(cb.HeightInches)).ToString(CultureInfo.InvariantCulture);
        string jc = FormatAlignmentJc(cb.Alignment);

        var drawing = new XElement(W + "drawing",
            new XElement(Wp + "inline",
                new XAttribute("distT", "0"),
                new XAttribute("distB", "0"),
                new XAttribute("distL", "0"),
                new XAttribute("distR", "0"),
                new XElement(Wp + "extent", new XAttribute("cx", cxStr), new XAttribute("cy", cyStr)),
                new XElement(Wp + "effectExtent", new XAttribute("l", "0"), new XAttribute("t", "0"), new XAttribute("r", "0"), new XAttribute("b", "0")),
                new XElement(Wp + "docPr", new XAttribute("id", idStr), new XAttribute("name", string.Create(CultureInfo.InvariantCulture, $"Extended Chart {n}"))),
                new XElement(Wp + "cNvGraphicFramePr",
                    new XElement(A + "graphicFrameLocks", new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName))),
                new XElement(A + "graphic",
                    new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
                    new XElement(A + "graphicData",
                        new XAttribute("uri", ExtendedChartXmlWriter.ChartExNamespace),
                        new XElement(Cx + "chart",
                            new XAttribute(XNamespace.Xmlns + "cx", Cx.NamespaceName),
                            new XAttribute(R + "id", chartExRid))))));

        body.Add(new XElement(W + "p",
            new XElement(W + "pPr",
                new XElement(W + "spacing", new XAttribute(W + "before", "80"), new XAttribute(W + "after", "80")),
                new XElement(W + "jc", new XAttribute(W + "val", jc))),
            new XElement(W + "r", drawing)));

        AppendOptionalCaptionParagraph(body, cb.Caption, cb.Alignment, ctx);
    }

    public static OoxmlChartModel PrepareChartWithCompanionParts(
        WordChartBlock cb,
        string chartPartPath,
        int chartIdx,
        WordBuildContext ctx)
    {
        OoxmlChartModel model = cb.Chart.ToModel();
        string? embeddedWorkbookRelId = model.EmbeddedWorkbookRelId;

        if (cb.EmbedWorkbook && string.IsNullOrEmpty(embeddedWorkbookRelId))
        {
            int wbNum = ++ctx.EmbeddedWorkbookCounter;
            byte[] xlsxBytes = ChartEmbeddedWorkbookBuilder.BuildMinimalXlsx(model);
            string embPath = string.Create(CultureInfo.InvariantCulture, $"word/embeddings/Microsoft_Excel_Worksheet{wbNum}.xlsx");
            string embTarget = string.Create(CultureInfo.InvariantCulture, $"../embeddings/Microsoft_Excel_Worksheet{wbNum}.xlsx");
            AddBinaryPartAndRelationship(
                ctx,
                chartPartPath,
                embPath,
                xlsxBytes,
                ChartEmbeddedWorkbookBuilder.EmbeddedWorkbookContentType,
                ChartEmbeddedWorkbookBuilder.EmbeddedPackageRelationshipType,
                embTarget,
                out embeddedWorkbookRelId);
        }

        if (model.IncludeStyleParts)
        {
            string? accentHex = model.PaletteColors.Count > 0 ? model.PaletteColors[0] : null;
            string stylePart = string.Create(CultureInfo.InvariantCulture, $"word/charts/style{chartIdx}.xml");
            string colorPart = string.Create(CultureInfo.InvariantCulture, $"word/charts/colors{chartIdx}.xml");
            AddXmlPartAndRelationship(
                ctx,
                chartPartPath,
                stylePart,
                XDocument.Parse(ChartStyleXmlWriter.BuildDefaultChartStyleXml(accentHex)),
                ChartStyleXmlWriter.StyleContentType,
                ChartStyleXmlWriter.StyleRelType,
                string.Create(CultureInfo.InvariantCulture, $"style{chartIdx}.xml"),
                out _);
            AddXmlPartAndRelationship(
                ctx,
                chartPartPath,
                colorPart,
                XDocument.Parse(ChartStyleXmlWriter.BuildDefaultChartColorStyleXml(model.PaletteColors)),
                ChartStyleXmlWriter.ColorStyleContentType,
                ChartStyleXmlWriter.ColorStyleRelType,
                string.Create(CultureInfo.InvariantCulture, $"colors{chartIdx}.xml"),
                out _);
        }

        string? userShapesRelId = model.UserShapesRelId;
        if (model.UserShapes.Count > 0 && string.IsNullOrEmpty(userShapesRelId))
        {
            int drwNum = ++ctx.ChartDrawingCounter;
            string drawingPart = string.Create(CultureInfo.InvariantCulture, $"word/drawings/drawing{drwNum}.xml");
            string drawingTarget = string.Create(CultureInfo.InvariantCulture, $"../drawings/drawing{drwNum}.xml");
            AddXmlPartAndRelationship(
                ctx,
                chartPartPath,
                drawingPart,
                XDocument.Parse(ChartStyleXmlWriter.BuildUserShapesXml(model.UserShapes)),
                ChartStyleXmlWriter.DrawingContentType,
                ChartStyleXmlWriter.DrawingRelType,
                drawingTarget,
                out userShapesRelId);
        }

        if (embeddedWorkbookRelId != model.EmbeddedWorkbookRelId || userShapesRelId != model.UserShapesRelId)
        {
            model = new OoxmlChartModel
            {
                ChartType = model.ChartType,
                SecondaryChartType = model.SecondaryChartType,
                Title = model.Title,
                Categories = model.Categories,
                CategoryFormulaRef = model.CategoryFormulaRef,
                Series = model.Series,
                SecondarySeries = model.SecondarySeries,
                LegendPosition = model.LegendPosition,
                LegendOverlay = model.LegendOverlay,
                CategoryAxis = model.CategoryAxis,
                ValueAxis = model.ValueAxis,
                SecondaryValueAxis = model.SecondaryValueAxis,
                ShowDataLabels = model.ShowDataLabels,
                DataLabelsShowPercent = model.DataLabelsShowPercent,
                DataLabelsShowCategory = model.DataLabelsShowCategory,
                HoleSizePercent = model.HoleSizePercent,
                ScatterStyle = model.ScatterStyle,
                RadarStyle = model.RadarStyle,
                BubbleScalePercent = model.BubbleScalePercent,
                PaletteColors = model.PaletteColors,
                EmbeddedWorkbookRelId = embeddedWorkbookRelId,
                EmbeddedWorkbookAutoUpdate = model.EmbeddedWorkbookAutoUpdate,
                View3D = model.View3D,
                PivotSourceName = model.PivotSourceName,
                PivotSourceFormatId = model.PivotSourceFormatId,
                IncludeStyleParts = model.IncludeStyleParts,
                OfPieSplitPosition = model.OfPieSplitPosition,
                UserShapes = model.UserShapes,
                UserShapesRelId = userShapesRelId
            };
        }

        return model;
    }

    public static bool DocumentNeedsCompanionRootNamespaces(WordDocumentBuilder doc)
    {
        List<WordBlock> blocks = doc.Blocks;
        for (int i = 0; i < blocks.Count; i++)
        {
            switch (blocks[i])
            {
                case WordExtendedChartBlock:
                    return true;
                case WordParagraphBlock pb when ParagraphHasSmartTag(pb.Paragraph):
                    return true;
                case WordTableBlock tb when TableHasSmartTag(tb.Table):
                    return true;
                case WordContentControlBlock cb when ContentControlHasSmartTag(cb.Control):
                    return true;
            }
        }

        return false;
    }

    private static XDocument BuildGlossaryDocumentXml(WordDocumentBuilder doc)
    {
        var docParts = new XElement(W + "docParts");
        IReadOnlyList<WordGlossaryEntry> entries = doc.GlossaryEntries;
        for (int i = 0; i < entries.Count; i++)
        {
            WordGlossaryEntry entry = entries[i];
            Guid entryGuid = entry.EntryGuid ?? CreateDeterministicGuid(0x474C4F53, (short)(i + 1), 0x0001);
            var docPartPr = new XElement(W + "docPartPr",
                new XElement(W + "name", new XAttribute(W + "val", OoxmlXmlSecurity.StripInvalidXmlChars(entry.Name))),
                new XElement(W + "category",
                    new XElement(W + "name", new XAttribute(W + "val", OoxmlXmlSecurity.StripInvalidXmlChars(entry.Category))),
                    new XElement(W + "gallery", new XAttribute(W + "val", OoxmlXmlSecurity.StripInvalidXmlChars(entry.Gallery)))));

            if (!string.IsNullOrWhiteSpace(entry.Description))
            {
                docPartPr.Add(new XElement(W + "description",
                    new XAttribute(W + "val", OoxmlXmlSecurity.StripInvalidXmlChars(entry.Description))));
            }

            docPartPr.Add(new XElement(W + "guid",
                new XAttribute(W + "val", WordFontObfuscator.FormatFontKey(entryGuid))));

            var body = new XElement(W + "docPartBody");
            if (entry.Paragraphs.Count == 0)
            {
                body.Add(new XElement(W + "p"));
            }
            else
            {
                for (int p = 0; p < entry.Paragraphs.Count; p++)
                {
                    body.Add(WordXmlWriter.BuildParagraphElement(entry.Paragraphs[p], doc));
                }
            }

            docParts.Add(new XElement(W + "docPart", docPartPr, body));
        }

        var root = new XElement(W + "glossaryDocument",
            new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
            docParts);
        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    private static XDocument BuildDocumentTasksXml(WordDocumentBuilder doc)
    {
        var root = new XElement(T + "Tasks", new XAttribute(XNamespace.Xmlns + "t", T.NamespaceName));
        IReadOnlyList<WordDocumentTask> tasks = doc.DocumentTasks;
        int eventSeq = 1;

        for (int i = 0; i < tasks.Count; i++)
        {
            WordDocumentTask task = tasks[i];
            string taskId = NormalizeBracedGuid(task.TaskId, CreateDeterministicGuid(0x5441534B, (short)(i + 1), 0x0001));
            DateTime baseTime = task.CreatedUtc.HasValue
                ? (task.CreatedUtc.Value.Kind == DateTimeKind.Utc ? task.CreatedUtc.Value : task.CreatedUtc.Value.ToUniversalTime())
                : doc.Metadata.ModifiedUtcValue;
            string authorName = OoxmlXmlSecurity.StripInvalidXmlChars(string.IsNullOrWhiteSpace(task.AuthorName) ? "Morion" : task.AuthorName);
            string authorId = OoxmlXmlSecurity.StripInvalidXmlChars(string.IsNullOrWhiteSpace(task.AuthorUserId) ? "morion@local" : task.AuthorUserId);
            string provider = OoxmlXmlSecurity.StripInvalidXmlChars(string.IsNullOrWhiteSpace(task.UserProvider) ? "None" : task.UserProvider);

            var taskEl = new XElement(T + "Task", new XAttribute("id", taskId));
            if (!string.IsNullOrWhiteSpace(task.CommentAnchorId))
            {
                taskEl.Add(new XElement(T + "Anchor",
                    new XElement(T + "Comment", new XAttribute("id", OoxmlXmlSecurity.StripInvalidXmlChars(task.CommentAnchorId.Trim())))));
            }

            var historyEl = new XElement(T + "History");
            int secOffset = 0;
            historyEl.Add(CreateTaskEvent(baseTime.AddSeconds(secOffset++), eventSeq++, authorId, authorName, provider, new XElement(T + "Create")));

            if (!string.IsNullOrWhiteSpace(task.Title))
            {
                historyEl.Add(CreateTaskEvent(
                    baseTime.AddSeconds(secOffset++),
                    eventSeq++,
                    authorId,
                    authorName,
                    provider,
                    new XElement(T + "SetTitle", new XAttribute("title", OoxmlXmlSecurity.StripInvalidXmlChars(task.Title)))));
            }

            if (!string.IsNullOrWhiteSpace(task.AssigneeName) || !string.IsNullOrWhiteSpace(task.AssigneeUserId))
            {
                string assigneeName = OoxmlXmlSecurity.StripInvalidXmlChars(string.IsNullOrWhiteSpace(task.AssigneeName) ? task.AssigneeUserId! : task.AssigneeName);
                string assigneeId = OoxmlXmlSecurity.StripInvalidXmlChars(string.IsNullOrWhiteSpace(task.AssigneeUserId) ? assigneeName : task.AssigneeUserId);
                historyEl.Add(CreateTaskEvent(
                    baseTime.AddSeconds(secOffset++),
                    eventSeq++,
                    authorId,
                    authorName,
                    provider,
                    new XElement(T + "Assign",
                        new XAttribute("userId", assigneeId),
                        new XAttribute("userName", assigneeName),
                        new XAttribute("userProvider", provider))));
            }

            if (task.StartDateUtc.HasValue || task.DueDateUtc.HasValue)
            {
                var sched = new XElement(T + "Schedule");
                if (task.StartDateUtc.HasValue)
                {
                    DateTime st = task.StartDateUtc.Value.Kind == DateTimeKind.Utc ? task.StartDateUtc.Value : task.StartDateUtc.Value.ToUniversalTime();
                    sched.Add(new XAttribute("startDate", st.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)));
                }

                if (task.DueDateUtc.HasValue)
                {
                    DateTime due = task.DueDateUtc.Value.Kind == DateTimeKind.Utc ? task.DueDateUtc.Value : task.DueDateUtc.Value.ToUniversalTime();
                    sched.Add(new XAttribute("dueDate", due.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)));
                }

                historyEl.Add(CreateTaskEvent(baseTime.AddSeconds(secOffset++), eventSeq++, authorId, authorName, provider, sched));
            }

            if (task.PercentComplete.HasValue)
            {
                historyEl.Add(CreateTaskEvent(
                    baseTime.AddSeconds(secOffset++),
                    eventSeq++,
                    authorId,
                    authorName,
                    provider,
                    new XElement(T + "Progress",
                        new XAttribute("percentComplete", Math.Clamp(task.PercentComplete.Value, 0, 100).ToString(CultureInfo.InvariantCulture)))));
            }

            if (task.Priority.HasValue)
            {
                historyEl.Add(CreateTaskEvent(
                    baseTime.AddSeconds(secOffset++),
                    eventSeq++,
                    authorId,
                    authorName,
                    provider,
                    new XElement(T + "Priority",
                        new XAttribute("value", Math.Clamp(task.Priority.Value, 0, 10).ToString(CultureInfo.InvariantCulture)))));
            }

            taskEl.Add(historyEl);
            root.Add(taskEl);
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    private static XElement CreateTaskEvent(
        DateTime timeUtc,
        int seq,
        string userId,
        string userName,
        string userProvider,
        XElement payload)
    {
        Guid eventGuid = CreateDeterministicGuid(0x45564E54, (short)seq, 0x0001);
        return new XElement(T + "Event",
            new XAttribute("time", timeUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)),
            new XAttribute("id", WordFontObfuscator.FormatFontKey(eventGuid)),
            new XElement(T + "Attribution",
                new XAttribute("userId", userId),
                new XAttribute("userName", userName),
                new XAttribute("userProvider", userProvider)),
            payload);
    }

    private static XDocument BuildWebSettingsXml(WordWebSettingsOptions opts)
    {
        var root = new XElement(W + "webSettings", new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName));

        if (opts.Divs.Count > 0)
        {
            var divsEl = new XElement(W + "divs");
            for (int i = 0; i < opts.Divs.Count; i++)
            {
                WordWebDivOptions d = opts.Divs[i];
                var divEl = new XElement(W + "div",
                    new XAttribute(W + "id", Math.Max(1, d.Id).ToString(CultureInfo.InvariantCulture)));
                if (d.BlockQuote) divEl.Add(new XElement(W + "blockQuote"));
                if (d.BodyDiv) divEl.Add(new XElement(W + "bodyDiv"));
                divEl.Add(
                    new XElement(W + "marLeft", new XAttribute(W + "val", d.MarginLeftTwips.ToString(CultureInfo.InvariantCulture))),
                    new XElement(W + "marRight", new XAttribute(W + "val", d.MarginRightTwips.ToString(CultureInfo.InvariantCulture))),
                    new XElement(W + "marTop", new XAttribute(W + "val", d.MarginTopTwips.ToString(CultureInfo.InvariantCulture))),
                    new XElement(W + "marBottom", new XAttribute(W + "val", d.MarginBottomTwips.ToString(CultureInfo.InvariantCulture))));
                divsEl.Add(divEl);
            }

            root.Add(divsEl);
        }

        if (!string.IsNullOrWhiteSpace(opts.Encoding))
        {
            root.Add(new XElement(W + "encoding", new XAttribute(W + "val", OoxmlXmlSecurity.StripInvalidXmlChars(opts.Encoding.Trim()))));
        }

        if (opts.OptimizeForBrowser) root.Add(new XElement(W + "optimizeForBrowser"));
        if (opts.RelyOnVml.HasValue)
        {
            root.Add(opts.RelyOnVml.Value
                ? new XElement(W + "relyOnVML")
                : new XElement(W + "relyOnVML", new XAttribute(W + "val", "0")));
        }

        if (opts.AllowPng) root.Add(new XElement(W + "allowPNG"));
        if (opts.DoNotRelyOnCss) root.Add(new XElement(W + "doNotRelyOnCSS"));
        if (opts.DoNotSaveAsSingleFile) root.Add(new XElement(W + "doNotSaveAsSingleFile"));
        if (opts.DoNotOrganizeInFolder) root.Add(new XElement(W + "doNotOrganizeInFolder"));
        if (opts.DoNotUseLongFileNames) root.Add(new XElement(W + "doNotUseLongFileNames"));
        if (opts.PixelsPerInch.HasValue && opts.PixelsPerInch.Value > 0)
        {
            root.Add(new XElement(W + "pixelsPerInch", new XAttribute(W + "val", opts.PixelsPerInch.Value.ToString(CultureInfo.InvariantCulture))));
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    private static XDocument BuildStylesWithEffectsXml(WordDocumentBuilder doc)
    {
        XDocument stylesDoc = WordStylesWriter.BuildStylesXml(doc);
        XElement root = stylesDoc.Root!;
        if (root.Attribute(XNamespace.Xmlns + "w14") is null)
        {
            root.Add(new XAttribute(XNamespace.Xmlns + "w14", W14.NamespaceName));
        }

        if (root.Attribute(XNamespace.Xmlns + "mc") is null)
        {
            root.Add(new XAttribute(XNamespace.Xmlns + "mc", Mc.NamespaceName));
        }

        if (root.Attribute(Mc + "Ignorable") is null)
        {
            root.Add(new XAttribute(Mc + "Ignorable", "w14"));
        }

        return stylesDoc;
    }

    private static void AddOptionalCoverProp(XElement root, string localName, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            root.Add(new XElement(Cppr + localName, OoxmlXmlSecurity.StripInvalidXmlChars(value)));
        }
    }

    private static void AppendOptionalCaptionParagraph(XElement body, string? caption, TextAlignment alignment, WordBuildContext ctx)
    {
        if (string.IsNullOrWhiteSpace(caption))
        {
            return;
        }

        var cap = new WordParagraphBuilder().Align(alignment).SpacingBeforePt(2).SpacingAfterPt(8);
        cap.AddRun(caption, r => r.Italic().FontSize(9.0).Color(DocumentFluentPalette.TextSecondary));
        body.Add(WordXmlWriter.BuildParagraphElement(cap, ctx.Document, ctx: ctx));
    }

    private static string FormatAlignmentJc(TextAlignment align) => align switch
    {
        TextAlignment.Left => "left",
        TextAlignment.Right => "right",
        _ => "center"
    };

    private static void AddXmlPartAndRelationship(
        WordBuildContext ctx,
        string sourcePartPath,
        string targetPartPath,
        XDocument doc,
        string contentType,
        string relType,
        string relTarget,
        out string relId)
    {
        if (ctx.TemplatePackage is { } tpl)
        {
            tpl.XmlParts[targetPartPath] = doc;
            tpl.SetOverrideContentType(targetPartPath, contentType);
            relId = tpl.AddRelationship(sourcePartPath, relType, relTarget);
        }
        else
        {
            ctx.Package.AddXmlPart(targetPartPath, doc, contentType);
            relId = ctx.Package.AddRelationship(sourcePartPath, relType, relTarget);
        }
    }

    private static void AddBinaryPartAndRelationship(
        WordBuildContext ctx,
        string sourcePartPath,
        string targetPartPath,
        byte[] bytes,
        string contentType,
        string relType,
        string relTarget,
        out string relId)
    {
        if (ctx.TemplatePackage is { } tpl)
        {
            tpl.BinaryParts[targetPartPath] = bytes;
            tpl.SetOverrideContentType(targetPartPath, contentType);
            relId = tpl.AddRelationship(sourcePartPath, relType, relTarget);
        }
        else
        {
            ctx.Package.AddBinaryPart(targetPartPath, bytes);
            ctx.Package.AddOverrideContentType(targetPartPath, contentType);
            relId = ctx.Package.AddRelationship(sourcePartPath, relType, relTarget);
        }
    }

    private static bool ParagraphHasSmartTag(WordParagraphBuilder p)
    {
        if (p.HasSingleRun) return p.SingleRun?.Kind == WordRunKind.SmartTag;
        if (p.HasSinglePlainText || p.HasNoRuns) return false;
        List<WordRunBuilder> runs = p.Runs;
        for (int i = 0; i < runs.Count; i++)
        {
            if (runs[i].Kind == WordRunKind.SmartTag) return true;
        }

        return false;
    }

    private static bool TableHasSmartTag(WordTableBuilder table)
    {
        List<WordTableRowBuilder> rows = table.Rows;
        for (int r = 0; r < rows.Count; r++)
        {
            if (rows[r].HasPlainCellsOnly) continue;
            List<WordTableCellBuilder> cells = rows[r].Cells;
            for (int c = 0; c < cells.Count; c++)
            {
                WordTableCellBuilder cell = cells[c];
                List<WordParagraphBuilder> paras = cell.Paragraphs;
                for (int p = 0; p < paras.Count; p++)
                {
                    if (ParagraphHasSmartTag(paras[p])) return true;
                }

                if (cell.OrderedBlocks is { Count: > 0 } ordered)
                {
                    for (int b = 0; b < ordered.Count; b++)
                    {
                        if (ordered[b] is WordTableBuilder nested && TableHasSmartTag(nested))
                        {
                            return true;
                        }
                    }
                }
            }
        }

        return false;
    }

    private static bool ContentControlHasSmartTag(WordContentControlModel control)
    {
        for (int i = 0; i < control.RichParagraphs.Count; i++)
        {
            if (ParagraphHasSmartTag(control.RichParagraphs[i])) return true;
        }

        for (int i = 0; i < control.RepeatingItemParagraphs.Count; i++)
        {
            if (ParagraphHasSmartTag(control.RepeatingItemParagraphs[i])) return true;
        }

        return false;
    }

    private static Guid CreateDeterministicGuid(int a, short b, short c) =>
        new(a, b, c, 0x4D, 0x4F, 0x52, 0x49, 0x4F, 0x4E, 0x57, 0x33);

    private static string NormalizeBracedGuid(string? raw, Guid fallback)
    {
        if (!string.IsNullOrWhiteSpace(raw) && Guid.TryParse(raw.Trim(), out Guid parsed))
        {
            return WordFontObfuscator.FormatFontKey(parsed);
        }

        return WordFontObfuscator.FormatFontKey(fallback);
    }
}
