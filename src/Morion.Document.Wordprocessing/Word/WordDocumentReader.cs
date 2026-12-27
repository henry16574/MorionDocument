using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Equations;

namespace Morion.Document.Word;

/// <summary>
/// High-performance structured DOM reader for WordprocessingML (<c>.docx</c>, <c>.dotx</c>, and Flat OPC XML) documents.
/// Extracts paragraphs with run styles and hyperlinks, merged tables, bookmarks, comments, tracked changes, and headers/footers.
/// </summary>
public static partial class WordDocumentReader
{
    private const string RelHeaderSuffix = "/header";
    private const string RelFooterSuffix = "/footer";
    private const string RelCommentsSuffix = "/comments";

    /// <summary>Reads a Word document from a file path into a structured <see cref="WordReadDocument"/> DOM.</summary>
    public static WordReadDocument Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        return Read(File.ReadAllBytes(path));
    }

    /// <summary>Reads a Word document from a byte array (OPC ZIP or Flat OPC XML) into a structured <see cref="WordReadDocument"/> DOM.</summary>
    public static WordReadDocument Read(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        byte[] opcBytes = FlatOpcXmlConverter.UnwrapIfFlatOpc(bytes);
        using var ms = new MemoryStream(opcBytes, writable: false);
        return ReadOpcStream(ms);
    }

    /// <summary>Reads a Word document from a stream (OPC ZIP or Flat OPC XML) into a structured <see cref="WordReadDocument"/> DOM.</summary>
    public static WordReadDocument Read(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return Read(FlatOpcXmlConverter.ReadStreamBytes(stream));
    }

    private static WordReadDocument ReadOpcStream(Stream zipStream)
    {
        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);
        var xmlMap = new Dictionary<string, XDocument>(archive.Entries.Count, StringComparer.OrdinalIgnoreCase);
        var partNames = new List<string>(archive.Entries.Count);
        long totalUncompressed = 0;
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string norm = OoxmlXmlSecurity.NormalizeAndValidatePartPath(entry.FullName);
            if (string.IsNullOrEmpty(norm) || norm.EndsWith('/'))
            {
                continue;
            }

            partNames.Add(norm);
            if (norm.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                norm.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
            {
                using Stream s = entry.Open();
                xmlMap[norm] = OoxmlXmlSecurity.LoadSecureXDocumentBounded(s, ref totalUncompressed, norm);
            }
        }

        XDocument? ctDoc = LoadXmlPart(xmlMap, "[Content_Types].xml");
        if (OoxmlFormatCatalog.HasMacroParts(partNames, ctDoc))
        {
            throw new NotSupportedException("Macro-enabled OOXML Word documents are strictly prohibited.");
        }

        XDocument docXml = LoadXmlPart(xmlMap, "word/document.xml")
            ?? throw new InvalidDataException("Word package is missing required 'word/document.xml' part.");

        WordReadMetadata metadata = ParseCoreMetadata(LoadXmlPart(xmlMap, "docProps/core.xml"));
        Dictionary<string, int> styleHeadingLevels = ParseStyleHeadingLevels(LoadXmlPart(xmlMap, "word/styles.xml"));
        Dictionary<string, RelEntry> docRels = ParseRelationships(LoadXmlPart(xmlMap, "word/_rels/document.xml.rels"), "word");
        Dictionary<(int NumId, int Level), (string? Format, string? LevelText)> numberingLookup = ParseNumberingLookup(xmlMap, docRels);
        var readCtx = new WordReadContext(numberingLookup);

        var paragraphs = new List<WordReadParagraph>();
        var tables = new List<WordReadTable>();
        var bookmarks = new List<WordReadBookmark>();
        var trackedChanges = new List<WordReadTrackedChange>();

        XElement? body = docXml.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "body");
        if (body is not null)
        {
            ParseContainerChildren(body, docRels, styleHeadingLevels, paragraphs, tables, bookmarks, trackedChanges, readCtx);
            CollectFormattingRevisionsAndEditableRanges(body, readCtx.FormattingRevisions, readCtx.EditableRanges);
        }

        WordWritingDirection writingDirection = ParseSectionWritingDirection(body);
        List<WordReadSection> sections = ParseSections(body, docRels);
        List<WordReadComment> comments = ParseComments(xmlMap, docRels);
        List<WordReadThreadedCommentInfo> threadedComments = ParseThreadedComments(xmlMap, docRels, styleHeadingLevels);
        List<WordReadPerson> people = ParsePeople(xmlMap, docRels);
        List<WordReadFootnote> footnotes = ParseFootnotes(xmlMap, docRels, styleHeadingLevels);
        List<WordReadEndnote> endnotes = ParseEndnotes(xmlMap, docRels, styleHeadingLevels);
        List<WordReadCustomXmlPart> customXmlParts = ParseCustomXmlParts(xmlMap, docRels);
        List<WordReadBibliographySource> bibliographySources = ParseBibliographySources(customXmlParts);
        XDocument? settingsXml = LoadXmlPart(xmlMap, "word/settings.xml");
        WordReadMailMergeSettings? mailMerge = ParseMailMergeSettings(settingsXml, xmlMap);
        List<WordReadFontInfo> fontTable = ParseFontTable(xmlMap, docRels);
        List<WordReadAltChunk> altChunks = ParseAltChunks(body, docRels, ctDoc);
        WordReadNoteProperties? footnoteProps = ParseNoteProperties(settingsXml?.Root, "footnotePr");
        WordReadNoteProperties? endnoteProps = ParseNoteProperties(settingsXml?.Root, "endnotePr");
        XDocument? customPropsDoc = LoadXmlPart(xmlMap, OoxmlCustomPropertiesCodec.CustomPropertiesPartPath);
        IReadOnlyList<DocumentCustomProperty> customProperties = customPropsDoc is not null
            ? OoxmlCustomPropertiesCodec.ReadCustomProperties(customPropsDoc)
            : Array.Empty<DocumentCustomProperty>();
        XDocument? appPropsDoc = LoadXmlPart(xmlMap, OoxmlCustomPropertiesCodec.ExtendedPropertiesPartPath);
        DocumentExtendedProperties? extendedProperties = appPropsDoc is not null
            ? OoxmlCustomPropertiesCodec.ReadExtendedProperties(appPropsDoc)
            : null;
        (List<WordReadHeaderFooter> headers, List<WordReadHeaderFooter> footers) =
            ParseHeadersAndFooters(xmlMap, body, docRels, styleHeadingLevels);
        WordReadWaveThreeBundle waveThree = ParseWaveThreeParts(
            archive, xmlMap, docXml, body, docRels, styleHeadingLevels, settingsXml, customXmlParts, readCtx);

        int totalParaChars = 0;
        for (int i = 0; i < paragraphs.Count; i++)
        {
            int len = paragraphs[i].Text.Length;
            if (len > 0) totalParaChars += len + 2;
        }

        string fullText;
        if (totalParaChars == 0)
        {
            fullText = string.Empty;
        }
        else if (paragraphs.Count == 1)
        {
            fullText = paragraphs[0].Text;
        }
        else
        {
            var fullTextSb = new StringBuilder(totalParaChars);
            for (int i = 0; i < paragraphs.Count; i++)
            {
                if (paragraphs[i].Text.Length == 0) continue;
                if (fullTextSb.Length > 0) fullTextSb.AppendLine();
                fullTextSb.Append(paragraphs[i].Text);
            }

            fullText = fullTextSb.ToString();
        }
        string allText = BuildAllText(fullText, tables, headers, footers, footnotes, endnotes, comments, readCtx.TextBoxes);

        return new WordReadDocument(
            metadata, paragraphs, tables, bookmarks, comments, trackedChanges, headers, footers, fullText, writingDirection,
            footnotes, endnotes, readCtx.ContentControls, customXmlParts, readCtx.Images, readCtx.TextBoxes,
            readCtx.Fields, sections, readCtx.FormattingRevisions, allText,
            customProperties, extendedProperties, threadedComments, people, readCtx.Shapes,
            readCtx.LegacyFormFields, bibliographySources, mailMerge, fontTable, altChunks,
            footnoteProps, endnoteProps, waveThree);
    }

    private static void ParseContainerChildren(
        XElement container,
        Dictionary<string, RelEntry> rels,
        Dictionary<string, int> styleHeadingLevels,
        List<WordReadParagraph> paragraphs,
        List<WordReadTable> tables,
        List<WordReadBookmark>? bookmarks,
        List<WordReadTrackedChange>? trackedChanges,
        WordReadContext? readCtx = null)
    {
        foreach (XElement child in container.Elements())
        {
            switch (child.Name.LocalName)
            {
                case "p":
                    paragraphs.Add(ParseParagraph(child, rels, styleHeadingLevels, bookmarks, trackedChanges, readCtx));
                    break;
                case "tbl":
                    tables.Add(ParseTable(child, rels, styleHeadingLevels, bookmarks, trackedChanges, readCtx));
                    break;
                case "sdt":
                    if (readCtx is not null)
                    {
                        readCtx.ContentControls.Add(ParseContentControl(child));
                    }

                    XElement? content = child.Elements().FirstOrDefault(e => e.Name.LocalName == "sdtContent");
                    if (content is not null)
                    {
                        ParseContainerChildren(content, rels, styleHeadingLevels, paragraphs, tables, bookmarks, trackedChanges, readCtx);
                    }
                    break;
                case "customXml":
                    ParseContainerChildren(child, rels, styleHeadingLevels, paragraphs, tables, bookmarks, trackedChanges, readCtx);
                    break;
                case "bookmarkStart":
                    CollectBookmark(child, bookmarks);
                    break;
            }
        }
    }

    private static WordReadParagraph ParseParagraph(
        XElement pEl,
        Dictionary<string, RelEntry> rels,
        Dictionary<string, int> styleHeadingLevels,
        List<WordReadBookmark>? bookmarks,
        List<WordReadTrackedChange>? trackedChanges,
        WordReadContext? readCtx = null)
    {
        string? styleId = null;
        int? headingLevel = null;
        TextAlignment? alignment = null;
        bool isRightToLeft = false;
        int? numId = null;
        int? numLevel = null;
        double? spaceBeforePt = null, spaceAfterPt = null, lineSpacingMultiple = null;
        double? leftIndentPt = null, rightIndentPt = null, firstLineIndentPt = null, hangingIndentPt = null;
        string? shadingFillHex = null;
        bool keepNext = false, keepLines = false, pageBreakBefore = false;
        bool? widowControl = null;
        bool contextualSpacing = false, mirrorIndents = false, suppressAutoHyphens = false, suppressLineNumbers = false;
        bool? snapToGrid = null, kinsoku = null, overflowPunct = null, topLinePunct = null, autoSpaceDE = null, autoSpaceDN = null;
        string? verticalTextAlignment = null;
        WordReadBorders? borders = null;
        List<WordReadTabStop>? tabStops = null;

        XElement? pPr = pEl.Elements().FirstOrDefault(e => e.Name.LocalName == "pPr");
        if (pPr is not null)
        {
            foreach (XElement prop in pPr.Elements())
            {
                switch (prop.Name.LocalName)
                {
                    case "pStyle":
                        styleId = GetLocalAttr(prop, "val");
                        break;
                    case "bidi":
                        isRightToLeft = IsToggleEnabled(prop);
                        break;
                    case "keepNext":
                        keepNext = IsToggleEnabled(prop);
                        break;
                    case "keepLines":
                        keepLines = IsToggleEnabled(prop);
                        break;
                    case "pageBreakBefore":
                        pageBreakBefore = IsToggleEnabled(prop);
                        break;
                    case "widowControl":
                        widowControl = IsToggleEnabled(prop);
                        break;
                    case "numPr":
                        numLevel = TryParseInt(GetLocalAttr(prop.Elements().FirstOrDefault(e => e.Name.LocalName == "ilvl"), "val"));
                        numId = TryParseInt(GetLocalAttr(prop.Elements().FirstOrDefault(e => e.Name.LocalName == "numId"), "val"));
                        break;
                    case "pBdr":
                        borders = ParseBordersElement(prop);
                        break;
                    case "shd":
                        shadingFillHex = ParseShadingFillHex(prop);
                        break;
                    case "tabs":
                        foreach (XElement tabEl in prop.Elements())
                        {
                            if (tabEl.Name.LocalName != "tab") continue;
                            if (TryParseDouble(GetLocalAttr(tabEl, "pos")) is { } posTwips)
                            {
                                tabStops ??= new List<WordReadTabStop>();
                                tabStops.Add(new WordReadTabStop(
                                    posTwips / 20.0,
                                    GetLocalAttr(tabEl, "val") ?? "left",
                                    GetLocalAttr(tabEl, "leader")));
                            }
                        }
                        break;
                    case "spacing":
                        if (TryParseDouble(GetLocalAttr(prop, "before")) is { } beforeTw) spaceBeforePt = beforeTw / 20.0;
                        if (TryParseDouble(GetLocalAttr(prop, "after")) is { } afterTw) spaceAfterPt = afterTw / 20.0;
                        if (TryParseDouble(GetLocalAttr(prop, "line")) is { } lineVal &&
                            !string.Equals(GetLocalAttr(prop, "lineRule"), "exact", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(GetLocalAttr(prop, "lineRule"), "atLeast", StringComparison.OrdinalIgnoreCase))
                        {
                            lineSpacingMultiple = lineVal / 240.0;
                        }
                        break;
                    case "ind":
                        if (TryParseDouble(GetLocalAttr(prop, "left")) is { } indL) leftIndentPt = indL / 20.0;
                        if (TryParseDouble(GetLocalAttr(prop, "right")) is { } indR) rightIndentPt = indR / 20.0;
                        if (TryParseDouble(GetLocalAttr(prop, "firstLine")) is { } indF) firstLineIndentPt = indF / 20.0;
                        if (TryParseDouble(GetLocalAttr(prop, "hanging")) is { } indH) hangingIndentPt = indH / 20.0;
                        break;
                    case "outlineLvl":
                        if (int.TryParse(GetLocalAttr(prop, "val"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int lvl) &&
                            lvl is >= 0 and <= 8)
                        {
                            headingLevel = lvl + 1;
                        }
                        break;
                    case "jc":
                        alignment = ParseAlignment(GetLocalAttr(prop, "val"));
                        break;
                    case "contextualSpacing":
                        contextualSpacing = IsToggleEnabled(prop);
                        break;
                    case "mirrorIndents":
                        mirrorIndents = IsToggleEnabled(prop);
                        break;
                    case "suppressAutoHyphens":
                        suppressAutoHyphens = IsToggleEnabled(prop);
                        break;
                    case "suppressLineNumbers":
                        suppressLineNumbers = IsToggleEnabled(prop);
                        break;
                    case "snapToGrid":
                        snapToGrid = IsToggleEnabled(prop);
                        break;
                    case "textAlignment":
                        verticalTextAlignment = GetLocalAttr(prop, "val");
                        break;
                    case "kinsoku":
                        kinsoku = IsToggleEnabled(prop);
                        break;
                    case "overflowPunct":
                        overflowPunct = IsToggleEnabled(prop);
                        break;
                    case "topLinePunct":
                        topLinePunct = IsToggleEnabled(prop);
                        break;
                    case "autoSpaceDE":
                        autoSpaceDE = IsToggleEnabled(prop);
                        break;
                    case "autoSpaceDN":
                        autoSpaceDN = IsToggleEnabled(prop);
                        break;
                }
            }
        }

        string? numFormat = null;
        string? numLevelText = null;
        if (numId.HasValue && readCtx is not null &&
            readCtx.NumberingLevels.TryGetValue((numId.Value, numLevel ?? 0), out (string? Format, string? LevelText) numInfo))
        {
            numFormat = numInfo.Format;
            numLevelText = numInfo.LevelText;
        }

        if (!headingLevel.HasValue && !string.IsNullOrEmpty(styleId))
        {
            if (styleHeadingLevels.TryGetValue(styleId, out int mapped))
            {
                headingLevel = mapped;
            }
            else if (TryParseHeadingStyleName(styleId, out int inferred))
            {
                headingLevel = inferred;
            }
        }

        var runs = new List<WordReadRun>(1);
        string? singleRunText = null;
        StringBuilder? textSb = null;
        List<WordReadField>? paraFields = null;
        Stack<ActiveComplexField>? activeFields = null;
        CollectInlineElements(pEl, rels, styleHeadingLevels, runs, ref singleRunText, ref textSb, hyperlinkUri: null, bookmarks, trackedChanges, readCtx, ref paraFields, ref activeFields);

        string paragraphText = textSb is not null ? textSb.ToString() : (singleRunText ?? string.Empty);
        return new WordReadParagraph(
            paragraphText, styleId, headingLevel, alignment, runs, isRightToLeft,
            numId, numLevel, numFormat, numLevelText,
            spaceBeforePt, spaceAfterPt, lineSpacingMultiple,
            leftIndentPt, rightIndentPt, firstLineIndentPt, hangingIndentPt,
            shadingFillHex, keepNext, keepLines, pageBreakBefore, widowControl,
            borders, tabStops, paraFields,
            contextualSpacing, mirrorIndents, suppressAutoHyphens, suppressLineNumbers,
            snapToGrid, verticalTextAlignment, kinsoku, overflowPunct, topLinePunct, autoSpaceDE, autoSpaceDN);
    }

    private static void AppendParagraphPiece(ref string? singleRunText, ref StringBuilder? textSb, string piece)
    {
        if (piece.Length == 0) return;
        if (textSb is not null)
        {
            textSb.Append(piece);
        }
        else if (singleRunText is null)
        {
            singleRunText = piece;
        }
        else
        {
            textSb = new StringBuilder(singleRunText.Length + piece.Length + 16);
            textSb.Append(singleRunText).Append(piece);
        }
    }

    private static int GetParagraphTextLength(string? singleRunText, StringBuilder? textSb) =>
        textSb is not null ? textSb.Length : (singleRunText?.Length ?? 0);

    private static string SliceParagraphText(string? singleRunText, StringBuilder? textSb, int start)
    {
        if (textSb is not null)
        {
            return textSb.ToString(start, textSb.Length - start);
        }

        if (singleRunText is null || start >= singleRunText.Length)
        {
            return string.Empty;
        }

        return start == 0 ? singleRunText : singleRunText[start..];
    }

    private static void CollectInlineElements(
        XElement parent,
        Dictionary<string, RelEntry> rels,
        Dictionary<string, int> styleHeadingLevels,
        List<WordReadRun> runs,
        ref string? singleRunText,
        ref StringBuilder? paragraphText,
        string? hyperlinkUri,
        List<WordReadBookmark>? bookmarks,
        List<WordReadTrackedChange>? trackedChanges,
        WordReadContext? readCtx,
        ref List<WordReadField>? paraFields,
        ref Stack<ActiveComplexField>? activeFields)
    {
        foreach (XElement child in parent.Elements())
        {
            switch (child.Name.LocalName)
            {
                case "r":
                    InspectRunExtras(child, rels, styleHeadingLevels, readCtx, ref paraFields, ref activeFields);
                    WordReadRun? run = ParseRun(child, hyperlinkUri);
                    if (run is not null)
                    {
                        runs.Add(run);
                        AppendParagraphPiece(ref singleRunText, ref paragraphText, run.Text);
                    }
                    break;

                case "hyperlink":
                    string? resolvedUri = ResolveHyperlinkUri(child, rels);
                    CollectInlineElements(child, rels, styleHeadingLevels, runs, ref singleRunText, ref paragraphText, resolvedUri ?? hyperlinkUri, bookmarks, trackedChanges, readCtx, ref paraFields, ref activeFields);
                    break;

                case "ins":
                case "moveTo":
                    int beforeLen = GetParagraphTextLength(singleRunText, paragraphText);
                    CollectInlineElements(child, rels, styleHeadingLevels, runs, ref singleRunText, ref paragraphText, hyperlinkUri, bookmarks, trackedChanges, readCtx, ref paraFields, ref activeFields);
                    if (trackedChanges is not null)
                    {
                        string insText = SliceParagraphText(singleRunText, paragraphText, beforeLen);
                        trackedChanges.Add(new WordReadTrackedChange(
                            WordTrackedChangeKind.Insertion,
                            GetLocalAttr(child, "author") ?? string.Empty,
                            ParseOptionalUtc(GetLocalAttr(child, "date")),
                            insText,
                            GetLocalAttr(child, "id")));
                    }
                    break;

                case "del":
                case "moveFrom":
                    if (trackedChanges is not null)
                    {
                        string delText = ExtractDeletionText(child);
                        trackedChanges.Add(new WordReadTrackedChange(
                            WordTrackedChangeKind.Deletion,
                            GetLocalAttr(child, "author") ?? string.Empty,
                            ParseOptionalUtc(GetLocalAttr(child, "date")),
                            delText,
                            GetLocalAttr(child, "id")));
                    }
                    break;

                case "bookmarkStart":
                    CollectBookmark(child, bookmarks);
                    break;

                case "sdt":
                    if (readCtx is not null)
                    {
                        readCtx.ContentControls.Add(ParseContentControl(child));
                    }

                    XElement? content = child.Elements().FirstOrDefault(e => e.Name.LocalName == "sdtContent");
                    if (content is not null)
                    {
                        CollectInlineElements(content, rels, styleHeadingLevels, runs, ref singleRunText, ref paragraphText, hyperlinkUri, bookmarks, trackedChanges, readCtx, ref paraFields, ref activeFields);
                    }
                    break;

                case "fldSimple":
                {
                    int beforeFldLen = GetParagraphTextLength(singleRunText, paragraphText);
                    CollectInlineElements(child, rels, styleHeadingLevels, runs, ref singleRunText, ref paragraphText, hyperlinkUri, bookmarks, trackedChanges, readCtx, ref paraFields, ref activeFields);
                    string? instr = GetLocalAttr(child, "instr");
                    if (!string.IsNullOrWhiteSpace(instr))
                    {
                        string res = SliceParagraphText(singleRunText, paragraphText, beforeFldLen);
                        var fld = new WordReadField(instr.Trim(), res, IsSimpleField: true);
                        (paraFields ??= new List<WordReadField>(2)).Add(fld);
                        readCtx?.Fields.Add(fld);
                    }
                    break;
                }

                case "smartTag":
                    RecordSmartTagFromElement(child, readCtx);
                    CollectInlineElements(child, rels, styleHeadingLevels, runs, ref singleRunText, ref paragraphText, hyperlinkUri, bookmarks, trackedChanges, readCtx, ref paraFields, ref activeFields);
                    break;

                case "AlternateContent":
                {
                    XElement? branch = child.Elements().FirstOrDefault(e => e.Name.LocalName == "Choice")
                        ?? child.Elements().FirstOrDefault(e => e.Name.LocalName == "Fallback");
                    if (branch is not null)
                    {
                        CollectInlineElements(branch, rels, styleHeadingLevels, runs, ref singleRunText, ref paragraphText, hyperlinkUri, bookmarks, trackedChanges, readCtx, ref paraFields, ref activeFields);
                    }
                    break;
                }

                case "customXml":
                case "dir":
                case "bdo":
                    CollectInlineElements(child, rels, styleHeadingLevels, runs, ref singleRunText, ref paragraphText, hyperlinkUri, bookmarks, trackedChanges, readCtx, ref paraFields, ref activeFields);
                    break;

                case "oMathPara":
                case "oMath":
                {
                    bool isDisplay = child.Name.LocalName == "oMathPara";
                    RecordEquationFromElement(child, isDisplay, readCtx);
                    string linear = OmmlXmlCodec.ExtractLinearText(child);
                    if (!string.IsNullOrWhiteSpace(linear))
                    {
                        runs.Add(new WordReadRun(linear, hyperlinkUri: hyperlinkUri));
                        AppendParagraphPiece(ref singleRunText, ref paragraphText, linear);
                    }
                    break;
                }
            }
        }
    }

    private static void InspectRunExtras(
        XElement rEl,
        Dictionary<string, RelEntry> rels,
        Dictionary<string, int> styleHeadingLevels,
        WordReadContext? readCtx,
        ref List<WordReadField>? paraFields,
        ref Stack<ActiveComplexField>? activeFields)
    {
        foreach (XElement child in rEl.Elements())
        {
            switch (child.Name.LocalName)
            {
                case "fldChar":
                {
                    string? charType = GetLocalAttr(child, "fldCharType");
                    if (string.Equals(charType, "begin", StringComparison.OrdinalIgnoreCase))
                    {
                        var fld = new ActiveComplexField();
                        XElement? ffData = child.Elements().FirstOrDefault(e => e.Name.LocalName == "ffData");
                        if (ffData is not null)
                        {
                            fld.PendingFormField = TryParseLegacyFormField(ffData);
                        }

                        (activeFields ??= new Stack<ActiveComplexField>(2)).Push(fld);
                    }
                    else if (string.Equals(charType, "separate", StringComparison.OrdinalIgnoreCase))
                    {
                        if (activeFields is { Count: > 0 }) activeFields.Peek().InResult = true;
                    }
                    else if (string.Equals(charType, "end", StringComparison.OrdinalIgnoreCase))
                    {
                        if (activeFields is { Count: > 0 })
                        {
                            ActiveComplexField finished = activeFields.Pop();
                            string instr = finished.Instruction.ToString().Trim();
                            string resultText = finished.Result.ToString();
                            if (instr.Length > 0)
                            {
                                var fld = new WordReadField(instr, resultText, IsSimpleField: false);
                                (paraFields ??= new List<WordReadField>(2)).Add(fld);
                                readCtx?.Fields.Add(fld);
                            }

                            if (finished.PendingFormField is { } ff && readCtx is not null)
                            {
                                WordReadLegacyFormField finalFf = ff.Kind == WordLegacyFormFieldKind.TextInput && resultText.Length > 0
                                    ? ff with { TextValue = resultText }
                                    : ff;
                                readCtx.LegacyFormFields.Add(finalFf);
                            }
                        }
                    }
                    break;
                }
                case "instrText":
                    if (activeFields is { Count: > 0 }) activeFields.Peek().Instruction.Append(child.Value);
                    break;
                case "t":
                    if (activeFields is { Count: > 0 } && activeFields.Peek().InResult)
                    {
                        activeFields.Peek().Result.Append(child.Value);
                    }
                    break;
                case "drawing":
                    if (readCtx is not null)
                    {
                        ParseDrawingElement(child, rels, styleHeadingLevels, readCtx);
                    }
                    break;
                case "AlternateContent":
                {
                    XElement? branch = child.Elements().FirstOrDefault(e => e.Name.LocalName == "Choice")
                        ?? child.Elements().FirstOrDefault(e => e.Name.LocalName == "Fallback");
                    if (branch is not null)
                    {
                        InspectRunExtras(branch, rels, styleHeadingLevels, readCtx, ref paraFields, ref activeFields);
                    }
                    break;
                }
                case "pict":
                    if (readCtx is not null)
                    {
                        foreach (XElement txbx in child.Descendants().Where(e => e.Name.LocalName == "txbxContent"))
                        {
                            var tbParas = new List<WordReadParagraph>();
                            var tbTables = new List<WordReadTable>();
                            ParseContainerChildren(txbx, rels, styleHeadingLevels, tbParas, tbTables, null, null, readCtx: null);
                            readCtx.TextBoxes.Add(new WordReadTextBox(JoinParagraphTexts(tbParas), tbParas, tbTables));
                        }
                    }
                    break;
            }
        }
    }

    private static WordReadRun? ParseRun(XElement rEl, string? hyperlinkUri)
    {
        string? singleText = null;
        StringBuilder? sb = null;
        foreach (XElement child in rEl.Elements())
        {
            string? piece = null;
            switch (child.Name.LocalName)
            {
                case "t": piece = child.Value; break;
                case "tab":
                case "ptab": piece = "\t"; break;
                case "br":
                case "cr": piece = "\n"; break;
                case "noBreakHyphen": piece = "-"; break;
                default: continue;
            }

            if (piece.Length == 0) continue;
            if (sb is not null)
            {
                sb.Append(piece);
            }
            else if (singleText is null)
            {
                singleText = piece;
            }
            else
            {
                sb = new StringBuilder(singleText.Length + piece.Length + 16);
                sb.Append(singleText).Append(piece);
            }
        }

        string? runText = sb is not null ? sb.ToString() : singleText;
        if (string.IsNullOrEmpty(runText)) return null;

        bool bold = false, italic = false, underline = false, strike = false;
        bool isSub = false, isSup = false, isCaps = false, isSmallCaps = false, isDstrike = false, isVanish = false, isRtl = false;
        bool hasGlow = false, hasShadow = false, hasReflection = false;
        bool isEmboss = false, isImprint = false, isOutline = false, isTextShadow = false, isSpecVanish = false, isNoProof = false;
        string? colorHex = null, fontName = null, charStyleId = null, highlight = null, underlineStyle = null, shdFill = null, lang = null, emphasisMark = null;
        double? fontSizePt = null, kerningPt = null, positionPt = null;
        int? charScalePercent = null;

        XElement? rPr = rEl.Elements().FirstOrDefault(e => e.Name.LocalName == "rPr");
        if (rPr is not null)
        {
            foreach (XElement prop in rPr.Elements())
            {
                switch (prop.Name.LocalName)
                {
                    case "rStyle": charStyleId = GetLocalAttr(prop, "val"); break;
                    case "b": bold = IsToggleEnabled(prop); break;
                    case "i": italic = IsToggleEnabled(prop); break;
                    case "caps": isCaps = IsToggleEnabled(prop); break;
                    case "smallCaps": isSmallCaps = IsToggleEnabled(prop); break;
                    case "strike":
                        if (IsToggleEnabled(prop)) strike = true;
                        break;
                    case "dstrike":
                        if (IsToggleEnabled(prop)) { strike = true; isDstrike = true; }
                        break;
                    case "vanish": isVanish = IsToggleEnabled(prop); break;
                    case "rtl": isRtl = IsToggleEnabled(prop); break;
                    case "highlight": highlight = GetLocalAttr(prop, "val"); break;
                    case "u":
                        string? uVal = GetLocalAttr(prop, "val");
                        underlineStyle = uVal;
                        underline = !string.Equals(uVal, "none", StringComparison.OrdinalIgnoreCase);
                        break;
                    case "shd": shdFill = ParseShadingFillHex(prop); break;
                    case "vertAlign":
                        string? vaVal = GetLocalAttr(prop, "val");
                        isSup = string.Equals(vaVal, "superscript", StringComparison.OrdinalIgnoreCase);
                        isSub = string.Equals(vaVal, "subscript", StringComparison.OrdinalIgnoreCase);
                        break;
                    case "lang":
                        lang = GetLocalAttr(prop, "val") ?? GetLocalAttr(prop, "eastAsia") ?? GetLocalAttr(prop, "bidi");
                        break;
                    case "color":
                        string? cVal = GetLocalAttr(prop, "val");
                        if (!string.IsNullOrWhiteSpace(cVal) &&
                            !string.Equals(cVal, "auto", StringComparison.OrdinalIgnoreCase) &&
                            DocumentColor.TryNormalizeHex(cVal, out string normalizedHex))
                        {
                            colorHex = normalizedHex;
                        }
                        break;
                    case "sz":
                        if (double.TryParse(GetLocalAttr(prop, "val"), NumberStyles.Float, CultureInfo.InvariantCulture, out double halfPts) && halfPts > 0)
                        {
                            fontSizePt = halfPts / 2.0;
                        }
                        break;
                    case "rFonts":
                        fontName = GetLocalAttr(prop, "ascii")
                            ?? GetLocalAttr(prop, "hAnsi")
                            ?? GetLocalAttr(prop, "eastAsia")
                            ?? GetLocalAttr(prop, "cs");
                        break;
                    case "glow": hasGlow = true; break;
                    case "shadow":
                        if (prop.Name.NamespaceName.Contains("2010/wordml", StringComparison.OrdinalIgnoreCase))
                        {
                            hasShadow = true;
                        }
                        else
                        {
                            isTextShadow = IsToggleEnabled(prop);
                        }
                        break;
                    case "reflection": hasReflection = true; break;
                    case "outline": isOutline = IsToggleEnabled(prop); break;
                    case "emboss": isEmboss = IsToggleEnabled(prop); break;
                    case "imprint": isImprint = IsToggleEnabled(prop); break;
                    case "noProof": isNoProof = IsToggleEnabled(prop); break;
                    case "specVanish": isSpecVanish = IsToggleEnabled(prop); break;
                    case "em": emphasisMark = GetLocalAttr(prop, "val"); break;
                    case "w": charScalePercent = TryParseInt(GetLocalAttr(prop, "val")); break;
                    case "kern":
                        if (TryParseDouble(GetLocalAttr(prop, "val")) is { } kernHalf) kerningPt = kernHalf / 2.0;
                        break;
                    case "position":
                        if (TryParseDouble(GetLocalAttr(prop, "val")) is { } posHalf) positionPt = posHalf / 2.0;
                        break;
                }
            }
        }

        return new WordReadRun(
            runText, bold, italic, underline, strike, colorHex, fontSizePt, fontName, hyperlinkUri,
            charStyleId, highlight, isSub, isSup, isCaps, isSmallCaps, isDstrike, isVanish, isRtl,
            underlineStyle, shdFill, lang, hasGlow, hasShadow, hasReflection,
            kerningPt, positionPt, charScalePercent, emphasisMark, isEmboss, isImprint, isOutline, isTextShadow, isSpecVanish, isNoProof);
    }

    private static WordReadTable ParseTable(
        XElement tblEl,
        Dictionary<string, RelEntry> rels,
        Dictionary<string, int> styleHeadingLevels,
        List<WordReadBookmark>? bookmarks,
        List<WordReadTrackedChange>? trackedChanges,
        WordReadContext? readCtx = null)
    {
        string? tblStyleId = null;
        int? tblWidthTwips = null;
        string? tblShading = null;
        WordReadBorders? tblBorders = null;
        bool isFloating = false;
        TextAlignment? tblAlign = null;
        bool isBidiVisual = false;
        int? cellSpacingTwips = null;
        int? tblIndentTwips = null;
        string? tblCaption = null;
        string? tblDescription = null;
        string? tblLookHex = null;

        XElement? tblPr = tblEl.Elements().FirstOrDefault(e => e.Name.LocalName == "tblPr");
        if (tblPr is not null)
        {
            foreach (XElement prop in tblPr.Elements())
            {
                switch (prop.Name.LocalName)
                {
                    case "tblStyle": tblStyleId = GetLocalAttr(prop, "val"); break;
                    case "tblpPr": isFloating = true; break;
                    case "bidiVisual": isBidiVisual = IsToggleEnabled(prop); break;
                    case "jc": tblAlign = ParseAlignment(GetLocalAttr(prop, "val")); break;
                    case "tblCellSpacing":
                        if (!string.Equals(GetLocalAttr(prop, "type"), "pct", StringComparison.OrdinalIgnoreCase))
                        {
                            cellSpacingTwips = TryParseInt(GetLocalAttr(prop, "w"));
                        }
                        break;
                    case "tblInd":
                        if (!string.Equals(GetLocalAttr(prop, "type"), "pct", StringComparison.OrdinalIgnoreCase))
                        {
                            tblIndentTwips = TryParseInt(GetLocalAttr(prop, "w"));
                        }
                        break;
                    case "tblCaption": tblCaption = GetLocalAttr(prop, "val"); break;
                    case "tblDescription": tblDescription = GetLocalAttr(prop, "val"); break;
                    case "tblLook": tblLookHex = GetLocalAttr(prop, "val"); break;
                    case "tblW":
                        if (!string.Equals(GetLocalAttr(prop, "type"), "pct", StringComparison.OrdinalIgnoreCase))
                        {
                            tblWidthTwips = TryParseInt(GetLocalAttr(prop, "w"));
                        }
                        break;
                    case "shd": tblShading = ParseShadingFillHex(prop); break;
                    case "tblBorders": tblBorders = ParseBordersElement(prop); break;
                }
            }
        }

        List<int>? gridWidths = null;
        XElement? tblGrid = tblEl.Elements().FirstOrDefault(e => e.Name.LocalName == "tblGrid");
        if (tblGrid is not null)
        {
            foreach (XElement col in tblGrid.Elements())
            {
                if (col.Name.LocalName == "gridCol" && TryParseInt(GetLocalAttr(col, "w")) is { } cw)
                {
                    (gridWidths ??= new List<int>()).Add(cw);
                }
            }
        }

        var rows = new List<WordReadTableRow>();
        foreach (XElement trEl in tblEl.Elements())
        {
            if (trEl.Name.LocalName != "tr") continue;

            bool isHeader = false;
            int? heightTwips = null;
            string? heightRule = null;
            XElement? trPr = trEl.Elements().FirstOrDefault(e => e.Name.LocalName == "trPr");
            if (trPr is not null)
            {
                XElement? tblHeader = trPr.Elements().FirstOrDefault(e => e.Name.LocalName == "tblHeader");
                if (tblHeader is not null) isHeader = IsToggleEnabled(tblHeader);
                XElement? trHeight = trPr.Elements().FirstOrDefault(e => e.Name.LocalName == "trHeight");
                if (trHeight is not null)
                {
                    heightTwips = TryParseInt(GetLocalAttr(trHeight, "val"));
                    heightRule = GetLocalAttr(trHeight, "hRule");
                }
            }

            var cells = new List<WordReadTableCell>();
            foreach (XElement tcEl in trEl.Elements())
            {
                if (tcEl.Name.LocalName != "tc") continue;
                cells.Add(ParseTableCell(tcEl, rels, styleHeadingLevels, bookmarks, trackedChanges, readCtx));
            }

            rows.Add(new WordReadTableRow(cells, isHeader, heightTwips, heightRule));
        }

        return new WordReadTable(
            rows, tblStyleId, tblWidthTwips, gridWidths, tblShading, tblBorders, isFloating,
            tblAlign, isBidiVisual, cellSpacingTwips, tblIndentTwips, tblCaption, tblDescription, tblLookHex);
    }

    private static WordReadTableCell ParseTableCell(
        XElement tcEl,
        Dictionary<string, RelEntry> rels,
        Dictionary<string, int> styleHeadingLevels,
        List<WordReadBookmark>? bookmarks,
        List<WordReadTrackedChange>? trackedChanges,
        WordReadContext? readCtx = null)
    {
        int gridSpan = 1;
        WordVerticalMergeKind vMerge = WordVerticalMergeKind.None;
        int? widthTwips = null;
        string? shadingHex = null;
        VerticalAlignment? vAlign = null;
        WordReadBorders? borders = null;
        bool fitText = false;
        bool noWrap = false;
        string? textDirection = null;

        XElement? tcPr = tcEl.Elements().FirstOrDefault(e => e.Name.LocalName == "tcPr");
        if (tcPr is not null)
        {
            foreach (XElement prop in tcPr.Elements())
            {
                switch (prop.Name.LocalName)
                {
                    case "tcW":
                        if (!string.Equals(GetLocalAttr(prop, "type"), "pct", StringComparison.OrdinalIgnoreCase))
                        {
                            widthTwips = TryParseInt(GetLocalAttr(prop, "w"));
                        }
                        break;
                    case "gridSpan":
                        if (int.TryParse(GetLocalAttr(prop, "val"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int gs) && gs > 1)
                        {
                            gridSpan = gs;
                        }
                        break;
                    case "vMerge":
                        string? vmVal = GetLocalAttr(prop, "val");
                        vMerge = string.Equals(vmVal, "restart", StringComparison.OrdinalIgnoreCase)
                            ? WordVerticalMergeKind.Restart
                            : WordVerticalMergeKind.Continue;
                        break;
                    case "shd":
                        shadingHex = ParseShadingFillHex(prop);
                        break;
                    case "tcBorders":
                        borders = ParseBordersElement(prop);
                        break;
                    case "noWrap":
                        noWrap = IsToggleEnabled(prop);
                        break;
                    case "tcFitText":
                        fitText = IsToggleEnabled(prop);
                        break;
                    case "textDirection":
                        textDirection = GetLocalAttr(prop, "val");
                        break;
                    case "vAlign":
                        string? vaVal = GetLocalAttr(prop, "val");
                        if (string.Equals(vaVal, "center", StringComparison.OrdinalIgnoreCase)) vAlign = VerticalAlignment.Middle;
                        else if (string.Equals(vaVal, "bottom", StringComparison.OrdinalIgnoreCase)) vAlign = VerticalAlignment.Bottom;
                        else if (string.Equals(vaVal, "top", StringComparison.OrdinalIgnoreCase)) vAlign = VerticalAlignment.Top;
                        break;
                }
            }
        }

        var paragraphs = new List<WordReadParagraph>();
        var nestedTables = new List<WordReadTable>();
        ParseContainerChildren(tcEl, rels, styleHeadingLevels, paragraphs, nestedTables, bookmarks, trackedChanges, readCtx);

        string cellText;
        if (paragraphs.Count == 0)
        {
            cellText = string.Empty;
        }
        else if (paragraphs.Count == 1)
        {
            cellText = paragraphs[0].Text;
        }
        else
        {
            var sb = new StringBuilder();
            for (int i = 0; i < paragraphs.Count; i++)
            {
                if (i > 0) sb.Append('\n');
                sb.Append(paragraphs[i].Text);
            }

            cellText = sb.ToString();
        }

        return new WordReadTableCell(cellText, paragraphs, gridSpan, vMerge, nestedTables, widthTwips, shadingHex, vAlign, borders, fitText, noWrap, textDirection);
    }
}
