using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;
using Morion.Document.Charts;
using Morion.Document.Equations;

namespace Morion.Document.Word;

internal static class WordAdvancedXmlWriter
{
    private static readonly XNamespace W = WordStylesWriter.W;
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";

    private const string RelSettings = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/settings";
    private const string RelHyperlink = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink";
    private const string RelFootnotes = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/footnotes";
    private const string RelEndnotes = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/endnotes";
    private const string RelComments = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/comments";
    private const string RelChart = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart";

    internal static readonly string[] SettingsChildOrder =
    [
        "writeProtection", "view", "zoom", "removePersonalInformation", "removeDateAndTime",
        "doNotDisplayPageBoundaries", "displayBackgroundShape", "printPostScriptOverText",
        "printFractionalCharacterWidth", "printFormsData", "embedTrueTypeFonts",
        "embedSystemFonts", "saveSubsetFonts", "saveFormsData", "mirrorMargins",
        "alignBordersAndEdges", "bordersDoNotSurroundHeader", "bordersDoNotSurroundFooter",
        "gutterAtTop", "hideSpellingErrors", "hideGrammaticalErrors", "activeWritingStyle",
        "proofState", "formsDesign", "attachedTemplate", "linkStyles", "stylePaneFormatFilter",
        "stylePaneSortMethod", "documentType", "mailMerge", "revisionView", "trackRevisions",
        "doNotTrackMoves", "doNotTrackFormatting", "documentProtection", "autoFormatOverride",
        "styleLockTheme", "styleLockStyles", "defaultTabStop", "autoHyphenation",
        "consecutiveHyphenLimit", "hyphenationZone", "doNotHyphenateCaps", "showEnvelope",
        "summaryLength", "clickAndTypeStyle", "defaultTableStyle", "evenAndOddHeaders",
        "bookFoldRevPrinting", "bookFoldPrinting", "bookFoldPrintingSheets",
        "drawingGridHorizontalSpacing", "drawingGridVerticalSpacing",
        "displayHorizontalDrawingGridEvery", "displayVerticalDrawingGridEvery",
        "doNotUseMarginsForDrawingGridOrigin", "drawingGridHorizontalOrigin",
        "drawingGridVerticalOrigin", "doNotShadeFormData", "noPunctuationKerning",
        "characterSpacingControl", "printTwoOnOne", "strictFirstAndLastChars",
        "noLineBreaksAfter", "noLineBreaksBefore", "savePreviewPicture", "doNotValidateAgainstSchema",
        "saveInvalidXml", "ignoreMixedContent", "alwaysShowPlaceholderText", "doNotDemarcateInvalidXml",
        "saveXmlDataOnly", "useXSLTWhenSaving", "saveThroughXslt", "showXMLTags",
        "alwaysMergeEmptyNamespace", "updateFields", "hdrShapeDefaults", "footnotePr",
        "endnotePr", "compat", "docVars", "rsids", "mathPr", "attachedSchema",
        "themeFontLang", "clrSchemeMapping", "doNotIncludeSubdocsInStats",
        "doNotAutoCompressPictures", "forceUpgrade", "captions", "readModeInkLockDown",
        "smartTagType", "schemaLibrary", "shapeDefaults", "doNotEmbedSmartTags",
        "decimalSymbol", "listSeparator"
    ];

    public static void AppendTocBlocks(XElement body, WordTocBlock toc, WordBuildContext ctx)
    {
        bool isStatic = toc.DisplayMode == WordTocDisplayMode.StaticContent;
        if (!isStatic)
        {
            ctx.NeedsUpdateFields = true;
        }

        var sdtContent = new XElement(W + "sdtContent");

        if (!string.IsNullOrWhiteSpace(toc.Title))
        {
            var heading = new WordParagraphBuilder
            {
                StyleId = "TOCHeading"
            };
            heading.SpacingBeforePt(6).SpacingAfterPt(4).KeepNext();
            heading.AddRun(toc.Title, r => r.Bold().FontSize(14).Color(DocumentFluentPalette.TextPrimary));
            sdtContent.Add(WordXmlWriter.BuildParagraphElement(heading, ctx.Document, ctx: ctx));
        }

        if (isStatic && toc.StaticItems is { Count: > 0 } staticItems)
        {
            string leaderVal = toc.UseDottedLeader ? "dot" : "none";
            foreach (WordTocStaticItem item in staticItems)
            {
                int lvl = Math.Clamp(item.HeadingLevel, 1, 6);
                string tocStyle = string.Create(CultureInfo.InvariantCulture, $"TOC{Math.Clamp(lvl, 1, 3)}");
                int indentTwips = Math.Max(0, lvl - 1) * 320;
                var entryP = new XElement(
                    W + "p",
                    new XElement(
                        W + "pPr",
                        new XElement(W + "pStyle", new XAttribute(W + "val", tocStyle)),
                        new XElement(
                            W + "tabs",
                            new XElement(
                                W + "tab",
                                new XAttribute(W + "val", "right"),
                                new XAttribute(W + "leader", leaderVal),
                                new XAttribute(W + "pos", "9360"))),
                        new XElement(W + "spacing", new XAttribute(W + "after", "40")),
                        new XElement(W + "ind", new XAttribute(W + "left", indentTwips.ToString(CultureInfo.InvariantCulture)))),
                    new XElement(
                        W + "r",
                        new XElement(
                            W + "t",
                            new XAttribute(XNamespace.Xml + "space", "preserve"),
                            OoxmlXmlSecurity.StripInvalidXmlChars(item.Title))));

                if (toc.ShowPageNumbers)
                {
                    entryP.Add(new XElement(W + "r", new XElement(W + "tab")));
                    entryP.Add(new XElement(
                        W + "r",
                        new XElement(W + "t", Math.Max(1, item.PageNumber).ToString(CultureInfo.InvariantCulture))));
                }

                sdtContent.Add(entryP);

                if (!string.IsNullOrWhiteSpace(item.SummaryContent))
                {
                    int summaryIndent = indentTwips + 240;
                    sdtContent.Add(new XElement(
                        W + "p",
                        new XElement(
                            W + "pPr",
                            new XElement(W + "pStyle", new XAttribute(W + "val", "TOCSummary")),
                            new XElement(W + "spacing", new XAttribute(W + "after", "60")),
                            new XElement(W + "ind", new XAttribute(W + "left", summaryIndent.ToString(CultureInfo.InvariantCulture)))),
                        new XElement(
                            W + "r",
                            new XElement(
                                W + "rPr",
                                new XElement(W + "color", new XAttribute(W + "val", DocumentFluentPalette.TextSecondary)),
                                new XElement(W + "sz", new XAttribute(W + "val", "19")),
                                new XElement(W + "szCs", new XAttribute(W + "val", "19"))),
                            new XElement(
                                W + "t",
                                new XAttribute(XNamespace.Xml + "space", "preserve"),
                                OoxmlXmlSecurity.StripInvalidXmlChars(item.SummaryContent)))));
                }
            }
        }
        else
        {
            string instr = toc.ShowPageNumbers
                ? string.Format(CultureInfo.InvariantCulture, " TOC \\o \"1-{0}\" \\h \\z \\u ", Math.Clamp(toc.MaxLevel, 1, 9))
                : string.Format(CultureInfo.InvariantCulture, " TOC \\o \"1-{0}\" \\n \\h \\z \\u ", Math.Clamp(toc.MaxLevel, 1, 9));

            var tocPara = new XElement(W + "p",
                new XElement(W + "pPr",
                    new XElement(W + "pStyle", new XAttribute(W + "val", "TOC1"))),
                new XElement(W + "r",
                    new XElement(W + "fldChar", new XAttribute(W + "fldCharType", "begin"))),
                new XElement(W + "r",
                    new XElement(W + "instrText", new XAttribute(XNamespace.Xml + "space", "preserve"), instr)),
                new XElement(W + "r",
                    new XElement(W + "fldChar", new XAttribute(W + "fldCharType", "separate"))),
                new XElement(W + "r",
                    new XElement(W + "rPr",
                        new XElement(W + "i"),
                        new XElement(W + "iCs"),
                        new XElement(W + "color", new XAttribute(W + "val", DocumentFluentPalette.TextSecondary))),
                    new XElement(W + "t", "右鍵點擊「更新功能變數」或於開啟時自動更新目錄")),
                new XElement(W + "r",
                    new XElement(W + "fldChar", new XAttribute(W + "fldCharType", "end"))));

            sdtContent.Add(tocPara);
        }

        string modeTag = isStatic ? "morion:toc:static" : "morion:toc:index";
        var sdt = new XElement(
            W + "sdt",
            new XElement(
                W + "sdtPr",
                new XElement(W + "tag", new XAttribute(W + "val", modeTag)),
                new XElement(
                    W + "docPartObj",
                    new XElement(W + "docPartGallery", new XAttribute(W + "val", "Table of Contents")),
                    new XElement(W + "docPartUnique"))),
            sdtContent);

        body.Add(sdt);
    }

    public static XElement BuildSectionBreakParagraph(
        WordSectionBreakBlock sb,
        string? headerRid,
        string? footerRid)
    {
        return new XElement(W + "p",
            new XElement(W + "pPr",
                WordXmlWriter.BuildSectionProperties(sb.PreviousSectionSetup, headerRid, footerRid, sb.BreakType)));
    }

    public static void AppendChartBlock(XElement body, WordChartBlock cb, WordBuildContext ctx)
    {
        ctx.ChartCounter++;
        int chartIdx = ctx.ChartCounter;
        string chartPart = $"word/charts/chart{chartIdx}.xml";
        OoxmlChartModel resolvedModel = WordCompanionPartsXmlWriter.PrepareChartWithCompanionParts(cb, chartPart, chartIdx, ctx);
        ctx.AddChartPart(chartPart, ChartXmlWriter.BuildChartSpaceXml(resolvedModel));
        string currentPart = string.IsNullOrEmpty(ctx.CurrentPartPath) ? "word/document.xml" : ctx.CurrentPartPath;
        string sourceDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(Templates.TemplatePackage.BuildRelsPath(currentPart));
        string relTarget = Templates.TemplatePackage.BuildRelativeTarget(sourceDir, chartPart);
        string chartRid = ctx.AddRelationshipOnCurrentPart(RelChart, relTarget);

        uint docPrId = ctx.DocPrId++;
        string idStr = docPrId.ToString(CultureInfo.InvariantCulture);
        string cxStr = Math.Max(91440L, OoxmlUnits.InchesToEmu(cb.WidthInches)).ToString(CultureInfo.InvariantCulture);
        string cyStr = Math.Max(91440L, OoxmlUnits.InchesToEmu(cb.HeightInches)).ToString(CultureInfo.InvariantCulture);
        string jc = cb.Alignment switch
        {
            TextAlignment.Left => "left",
            TextAlignment.Right => "right",
            _ => "center"
        };

        var drawing = new XElement(W + "drawing",
            new XElement(Wp + "inline",
                new XAttribute("distT", "0"),
                new XAttribute("distB", "0"),
                new XAttribute("distL", "0"),
                new XAttribute("distR", "0"),
                new XElement(Wp + "extent", new XAttribute("cx", cxStr), new XAttribute("cy", cyStr)),
                new XElement(Wp + "effectExtent", new XAttribute("l", "0"), new XAttribute("t", "0"), new XAttribute("r", "0"), new XAttribute("b", "0")),
                new XElement(Wp + "docPr", new XAttribute("id", idStr), new XAttribute("name", $"Chart {chartIdx}")),
                new XElement(Wp + "cNvGraphicFramePr",
                    new XElement(A + "graphicFrameLocks", new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName))),
                new XElement(A + "graphic",
                    new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
                    new XElement(A + "graphicData",
                        new XAttribute("uri", "http://schemas.openxmlformats.org/drawingml/2006/chart"),
                        new XElement(C + "chart",
                            new XAttribute(XNamespace.Xmlns + "c", C.NamespaceName),
                            new XAttribute(R + "id", chartRid))))));

        body.Add(new XElement(W + "p",
            new XElement(W + "pPr",
                new XElement(W + "spacing", new XAttribute(W + "before", "80"), new XAttribute(W + "after", "80")),
                new XElement(W + "jc", new XAttribute(W + "val", jc))),
            new XElement(W + "r", drawing)));

        if (!string.IsNullOrWhiteSpace(cb.Caption))
        {
            var cap = new WordParagraphBuilder().Align(cb.Alignment).SpacingBeforePt(2).SpacingAfterPt(8);
            cap.AddRun(cb.Caption!, r => r.Italic().FontSize(9.0).Color(DocumentFluentPalette.TextSecondary));
            body.Add(WordXmlWriter.BuildParagraphElement(cap, ctx.Document, ctx: ctx));
        }
    }

    public static void AppendAdvancedRun(
        XElement pElem,
        WordRunBuilder run,
        WordBuildContext? ctx,
        bool defaultBold,
        string? defaultColorHex,
        double? defaultFontSizePt)
    {
        switch (run.Kind)
        {
            case WordRunKind.CrossReference:
                if (ctx is not null)
                {
                    ctx.NeedsUpdateFields = true;
                }

                string instr = run.CrossRefKind == WordCrossReferenceKind.PageNumber
                    ? $" PAGEREF {run.BookmarkName} \\h "
                    : $" REF {run.BookmarkName} \\h ";
                WordXmlWriter.AppendFieldRuns(pElem, instr, run, run.Text, defaultBold, defaultColorHex, defaultFontSizePt);
                break;

            case WordRunKind.ExternalHyperlink:
                XElement extRun = WordXmlWriter.BuildTextRun(run, defaultBold, defaultColorHex, defaultFontSizePt);
                if (ctx is not null && !string.IsNullOrEmpty(run.HyperlinkTarget))
                {
                    string relId = ctx.AddRelationshipOnCurrentPart(RelHyperlink, run.HyperlinkTarget, isExternal: true);
                    pElem.Add(new XElement(W + "hyperlink",
                        new XAttribute(R + "id", relId),
                        new XAttribute(W + "history", "1"),
                        extRun));
                }
                else
                {
                    pElem.Add(extRun);
                }
                break;

            case WordRunKind.InternalLink:
                XElement intRun = WordXmlWriter.BuildTextRun(run, defaultBold, defaultColorHex, defaultFontSizePt);
                if (!string.IsNullOrEmpty(run.BookmarkName))
                {
                    pElem.Add(new XElement(W + "hyperlink",
                        new XAttribute(W + "anchor", run.BookmarkName),
                        new XAttribute(W + "history", "1"),
                        intRun));
                }
                else
                {
                    pElem.Add(intRun);
                }
                break;

            case WordRunKind.FootnoteReference:
                if (ctx is not null && !ctx.DisallowsNestedAnnotations)
                {
                    int fnId = ctx.NextFootnoteId++;
                    ctx.Footnotes.Add((fnId, run.FootnoteText ?? string.Empty));
                    pElem.Add(new XElement(W + "r",
                        new XElement(W + "rPr",
                            new XElement(W + "rStyle", new XAttribute(W + "val", "FootnoteReference"))),
                        new XElement(W + "footnoteReference", new XAttribute(W + "id", fnId.ToString(CultureInfo.InvariantCulture)))));
                }
                break;

            case WordRunKind.EndnoteReference:
                if (ctx is not null && !ctx.DisallowsNestedAnnotations)
                {
                    int enId = ctx.NextEndnoteId++;
                    ctx.Endnotes.Add((enId, run.EndnoteText ?? string.Empty));
                    pElem.Add(new XElement(W + "r",
                        new XElement(W + "rPr",
                            new XElement(W + "rStyle", new XAttribute(W + "val", "EndnoteReference"))),
                        new XElement(W + "endnoteReference", new XAttribute(W + "id", enId.ToString(CultureInfo.InvariantCulture)))));
                }
                break;

            case WordRunKind.GenericField:
                if (ctx is not null)
                {
                    ctx.NeedsUpdateFields = true;
                }

                WordXmlWriter.AppendFieldRuns(
                    pElem,
                    run.FieldInstruction ?? " ",
                    run,
                    run.Text,
                    defaultBold,
                    defaultColorHex,
                    defaultFontSizePt);
                break;

            case WordRunKind.Tab:
                pElem.Add(new XElement(W + "r", new XElement(W + "tab")));
                break;

            case WordRunKind.EditableRangeStart:
                pElem.Add(WordOoxmlParityXmlWriter.BuildPermStartElement(run.PermId, run.PermEditorGroup, run.PermEditor));
                break;

            case WordRunKind.EditableRangeEnd:
                pElem.Add(WordOoxmlParityXmlWriter.BuildPermEndElement(run.PermId));
                break;

            case WordRunKind.CommentRange:
                if (ctx is not null && !ctx.DisallowsNestedAnnotations)
                {
                    int cId = ctx.AllocateCommentId();
                    string idStr = cId.ToString(CultureInfo.InvariantCulture);
                    DateTime effectiveDate = run.CommentDateUtc.HasValue
                        ? (run.CommentDateUtc.Value.Kind == DateTimeKind.Utc
                            ? run.CommentDateUtc.Value
                            : run.CommentDateUtc.Value.ToUniversalTime())
                        : ctx.Document.Metadata.ModifiedUtcValue;
                    string author = run.CommentAuthor ?? "Morion AIVA";
                    string initials = WordAdvancedHelper.ComputeInitials(author, run.CommentInitials);
                    ctx.Comments.Add((cId, author, initials, effectiveDate, run.CommentText ?? string.Empty));

                    pElem.Add(new XElement(W + "commentRangeStart", new XAttribute(W + "id", idStr)));
                    if (!string.IsNullOrEmpty(run.Text))
                    {
                        pElem.Add(WordXmlWriter.BuildTextRun(run, defaultBold, defaultColorHex, defaultFontSizePt));
                    }
                    pElem.Add(new XElement(W + "commentRangeEnd", new XAttribute(W + "id", idStr)));
                    pElem.Add(new XElement(W + "r",
                        new XElement(W + "rPr",
                            new XElement(W + "rStyle", new XAttribute(W + "val", "CommentReference"))),
                        new XElement(W + "commentReference", new XAttribute(W + "id", idStr))));
                }
                else if (!string.IsNullOrEmpty(run.Text))
                {
                    pElem.Add(WordXmlWriter.BuildTextRun(run, defaultBold, defaultColorHex, defaultFontSizePt));
                }
                break;

            case WordRunKind.RichCommentRange:
                if (ctx is not null && !ctx.DisallowsNestedAnnotations && run.ThreadedCommentOptions is { } tcOpts)
                {
                    ctx.HasModernComments = true;
                    int cId = ctx.AllocateCommentId(run.ExplicitCommentId);
                    if (run.ExplicitCommentId.HasValue)
                    {
                        ctx.RecordRequestedCommentIdMapping(run.ExplicitCommentId.Value, cId);
                    }

                    string idStr = cId.ToString(CultureInfo.InvariantCulture);
                    string paraId = ctx.AllocateParaId();
                    string durableId = ctx.AllocateDurableId();
                    ctx.CommentIdToParaId[cId] = paraId;
                    int? resolvedParentId = tcOpts.ParentCommentId.HasValue
                        ? ctx.ResolveMappedCommentId(tcOpts.ParentCommentId.Value)
                        : null;
                    string? parentParaId = resolvedParentId.HasValue &&
                                           ctx.CommentIdToParaId.TryGetValue(resolvedParentId.Value, out string? resolvedParent)
                        ? resolvedParent
                        : null;
                    DateTime effectiveDate = tcOpts.DateUtc.HasValue
                        ? (tcOpts.DateUtc.Value.Kind == DateTimeKind.Utc ? tcOpts.DateUtc.Value : tcOpts.DateUtc.Value.ToUniversalTime())
                        : ctx.Document.Metadata.ModifiedUtcValue;
                    string author = string.IsNullOrWhiteSpace(tcOpts.Author) ? "Morion" : tcOpts.Author;
                    string initials = WordAdvancedHelper.ComputeInitials(author, tcOpts.Initials);
                    IReadOnlyList<WordParagraphBuilder> commentParas = tcOpts.Paragraphs.Count > 0
                        ? tcOpts.Paragraphs
                        : [new WordParagraphBuilder().AddText(tcOpts.Text ?? string.Empty)];

                    ctx.RichComments.Add(new WordRichCommentEntry(
                        cId, author, initials, effectiveDate, commentParas, paraId, durableId,
                        parentParaId, tcOpts.IsResolved, tcOpts.UserId, tcOpts.ProviderId));

                    pElem.Add(new XElement(W + "commentRangeStart", new XAttribute(W + "id", idStr)));
                    if (!string.IsNullOrEmpty(run.Text))
                    {
                        pElem.Add(WordXmlWriter.BuildTextRun(run, defaultBold, defaultColorHex, defaultFontSizePt));
                    }

                    pElem.Add(new XElement(W + "commentRangeEnd", new XAttribute(W + "id", idStr)));
                    pElem.Add(new XElement(W + "r",
                        new XElement(W + "rPr",
                            new XElement(W + "rStyle", new XAttribute(W + "val", "CommentReference"))),
                        new XElement(W + "commentReference", new XAttribute(W + "id", idStr))));
                }
                else if (!string.IsNullOrEmpty(run.Text))
                {
                    pElem.Add(WordXmlWriter.BuildTextRun(run, defaultBold, defaultColorHex, defaultFontSizePt));
                }
                break;

            case WordRunKind.RichFootnoteReference:
                if (ctx is not null && !ctx.DisallowsNestedAnnotations && run.RichNoteParagraphs is { Count: > 0 } fnParas)
                {
                    int fnId = ctx.NextFootnoteId++;
                    ctx.RichFootnotes.Add(new WordRichNoteEntry(fnId, fnParas));
                    pElem.Add(new XElement(W + "r",
                        new XElement(W + "rPr", new XElement(W + "rStyle", new XAttribute(W + "val", "FootnoteReference"))),
                        new XElement(W + "footnoteReference", new XAttribute(W + "id", fnId.ToString(CultureInfo.InvariantCulture)))));
                }
                break;

            case WordRunKind.RichEndnoteReference:
                if (ctx is not null && !ctx.DisallowsNestedAnnotations && run.RichNoteParagraphs is { Count: > 0 } enParas)
                {
                    int enId = ctx.NextEndnoteId++;
                    ctx.RichEndnotes.Add(new WordRichNoteEntry(enId, enParas));
                    pElem.Add(new XElement(W + "r",
                        new XElement(W + "rPr", new XElement(W + "rStyle", new XAttribute(W + "val", "EndnoteReference"))),
                        new XElement(W + "endnoteReference", new XAttribute(W + "id", enId.ToString(CultureInfo.InvariantCulture)))));
                }
                break;

            case WordRunKind.LegacyFormField:
                if (run.LegacyFormField is { } formField)
                {
                    WordExtendedParityXmlWriter.AppendLegacyFormFieldRuns(pElem, formField);
                }
                break;

            case WordRunKind.SmartTag:
                WordCompanionPartsXmlWriter.AppendSmartTagRun(pElem, run, defaultBold, defaultColorHex, defaultFontSizePt);
                break;

            case WordRunKind.Equation:
            {
                MathRowNode ast = MathLatexParser.Parse(run.Text);
                MathEquationOptions eqOpts = run.EquationOptions ?? new MathEquationOptions(MathDisplayMode.Inline);
                pElem.Add(OmmlXmlCodec.ToOmmlElement(ast, MathDisplayMode.Inline, eqOpts));
                break;
            }
        }
    }

    public static void EmitOptionalParts(WordBuildContext ctx)
    {
        if (ctx.HasFootnotes)
        {
            XDocument footnotesDoc = ctx.RichFootnotes.Count > 0
                ? WordExtendedParityXmlWriter.BuildCombinedNotesXml(ctx, isEndnote: false)
                : BuildFootnotesXml(ctx.Footnotes);
            ctx.Package.AddXmlPart(
                "word/footnotes.xml",
                footnotesDoc,
                "application/vnd.openxmlformats-officedocument.wordprocessingml.footnotes+xml");
            ctx.Package.AddRelationship("word/document.xml", RelFootnotes, "footnotes.xml");
        }

        if (ctx.HasEndnotes)
        {
            WordOoxmlParityXmlWriter.EmitEndnotesPart(ctx);
        }

        if (ctx.HasComments)
        {
            XDocument commentsDoc = (ctx.HasModernComments || ctx.RichComments.Count > 0)
                ? WordExtendedParityXmlWriter.BuildCombinedCommentsXml(ctx)
                : BuildCommentsXml(ctx.Comments);
            ctx.Package.AddXmlPart(
                "word/comments.xml",
                commentsDoc,
                "application/vnd.openxmlformats-officedocument.wordprocessingml.comments+xml");
            ctx.Package.AddRelationship("word/document.xml", RelComments, "comments.xml");
        }

        if (WordCompanionPartsXmlWriter.NeedsSettingsPart(ctx))
        {
            ctx.Package.AddXmlPart(
                "word/settings.xml",
                WordCompanionPartsXmlWriter.BuildFullSettingsXml(ctx),
                "application/vnd.openxmlformats-officedocument.wordprocessingml.settings+xml");
            ctx.Package.AddRelationship("word/document.xml", RelSettings, "settings.xml");
        }

        WordExtendedParityXmlWriter.EmitModernCommentAndPeopleParts(ctx);
        WordExtendedParityXmlWriter.EmitFontTablePart(ctx);

        if (ctx.Document.CustomXmlParts.Count > 0 ||
            ctx.Document.BibliographySources.Count > 0 ||
            ctx.Document.CoverPagePropertiesValue is { HasAnyValue: true })
        {
            WordOoxmlParityXmlWriter.EmitCustomXmlParts(ctx);
        }

        WordCompanionPartsXmlWriter.EmitCompanionOptionalParts(ctx);
    }

    public static void FlushToTemplatePackage(WordBuildContext ctx)
    {
        Templates.TemplatePackage? pkg = ctx.TemplatePackage;
        if (pkg is null)
        {
            return;
        }

        if (ctx.HasFootnotes)
        {
            const string footnotesPart = "word/footnotes.xml";
            XDocument built = ctx.RichFootnotes.Count > 0
                ? WordExtendedParityXmlWriter.BuildCombinedNotesXml(ctx, isEndnote: false)
                : BuildFootnotesXml(ctx.Footnotes);
            if (pkg.XmlParts.TryGetValue(footnotesPart, out XDocument? existingFn) && existingFn.Root is not null)
            {
                PropagateRootNamespaces(built.Root!, existingFn.Root);
                foreach (XElement fn in built.Root!.Elements(W + "footnote"))
                {
                    if ((string?)fn.Attribute(W + "type") is "separator" or "continuationSeparator" or "continuationNotice") continue;
                    existingFn.Root.Add(new XElement(fn));
                }
            }
            else
            {
                pkg.XmlParts[footnotesPart] = built;
            }

            pkg.SetOverrideContentType(footnotesPart, "application/vnd.openxmlformats-officedocument.wordprocessingml.footnotes+xml");
            EnsureTemplateDocumentRelationship(pkg, RelFootnotes, "footnotes.xml");
        }

        if (ctx.HasEndnotes)
        {
            const string endnotesPart = "word/endnotes.xml";
            XDocument built = ctx.RichEndnotes.Count > 0
                ? WordExtendedParityXmlWriter.BuildCombinedNotesXml(ctx, isEndnote: true)
                : WordOoxmlParityXmlWriter.BuildEndnotesXml(ctx.Endnotes);
            if (pkg.XmlParts.TryGetValue(endnotesPart, out XDocument? existingEn) && existingEn.Root is not null)
            {
                PropagateRootNamespaces(built.Root!, existingEn.Root);
                foreach (XElement en in built.Root!.Elements(W + "endnote"))
                {
                    if ((string?)en.Attribute(W + "type") is "separator" or "continuationSeparator" or "continuationNotice") continue;
                    existingEn.Root.Add(new XElement(en));
                }
            }
            else
            {
                pkg.XmlParts[endnotesPart] = built;
            }

            pkg.SetOverrideContentType(endnotesPart, "application/vnd.openxmlformats-officedocument.wordprocessingml.endnotes+xml");
            EnsureTemplateDocumentRelationship(pkg, RelEndnotes, "endnotes.xml");
        }

        if (ctx.HasComments)
        {
            const string commentsPart = "word/comments.xml";
            XDocument built = (ctx.HasModernComments || ctx.RichComments.Count > 0)
                ? WordExtendedParityXmlWriter.BuildCombinedCommentsXml(ctx)
                : BuildCommentsXml(ctx.Comments);
            if (pkg.XmlParts.TryGetValue(commentsPart, out XDocument? existingCm) && existingCm.Root is not null)
            {
                PropagateRootNamespaces(built.Root!, existingCm.Root);
                foreach (XElement cm in built.Root!.Elements(W + "comment"))
                {
                    existingCm.Root.Add(new XElement(cm));
                }
            }
            else
            {
                pkg.XmlParts[commentsPart] = built;
            }

            pkg.SetOverrideContentType(commentsPart, "application/vnd.openxmlformats-officedocument.wordprocessingml.comments+xml");
            EnsureTemplateDocumentRelationship(pkg, RelComments, "comments.xml");
        }

        WordExtendedParityXmlWriter.FlushModernCommentAndPeoplePartsToTemplatePackage(ctx, pkg);

        if (ctx.HasPartsNeedingRelNamespace)
        {
            foreach (string partPath in ctx.PartsNeedingRelNamespace)
            {
                if (pkg.XmlParts.TryGetValue(partPath, out XDocument? partDoc) &&
                    partDoc.Root is not null &&
                    partDoc.Root.Attribute(XNamespace.Xmlns + "r") is null)
                {
                    partDoc.Root.Add(new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName));
                }
            }
        }

        if (ctx.NeedsUpdateFields)
        {
            const string settingsPart = "word/settings.xml";
            if (pkg.XmlParts.TryGetValue(settingsPart, out XDocument? settingsDoc) && settingsDoc.Root is not null)
            {
                XElement? existing = settingsDoc.Root.Element(W + "updateFields");
                if (existing is not null)
                {
                    existing.SetAttributeValue(W + "val", "true");
                }
                else
                {
                    Templates.TemplateXmlHelpers.InsertElementInSchemaOrder(
                        settingsDoc.Root,
                        new XElement(W + "updateFields", new XAttribute(W + "val", "true")),
                        SettingsChildOrder);
                }
            }
            else
            {
                pkg.XmlParts[settingsPart] = BuildSettingsXml(displayBackgroundShape: false, updateFields: true);
            }

            pkg.SetOverrideContentType(settingsPart, "application/vnd.openxmlformats-officedocument.wordprocessingml.settings+xml");
            EnsureTemplateDocumentRelationship(pkg, RelSettings, "settings.xml");
        }
    }

    private static void PropagateRootNamespaces(XElement srcRoot, XElement dstRoot)
    {
        XNamespace mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";
        foreach (XAttribute attr in srcRoot.Attributes())
        {
            if (attr.IsNamespaceDeclaration && dstRoot.Attribute(attr.Name) is null)
            {
                dstRoot.Add(new XAttribute(attr.Name, attr.Value));
            }
        }

        string? srcIgnorable = (string?)srcRoot.Attribute(mc + "Ignorable");
        if (string.IsNullOrWhiteSpace(srcIgnorable))
        {
            return;
        }

        if (dstRoot.Attribute(XNamespace.Xmlns + "mc") is null)
        {
            dstRoot.Add(new XAttribute(XNamespace.Xmlns + "mc", mc.NamespaceName));
        }

        var prefixes = new HashSet<string>(StringComparer.Ordinal);
        string? existing = (string?)dstRoot.Attribute(mc + "Ignorable");
        if (!string.IsNullOrWhiteSpace(existing))
        {
            foreach (string p in existing.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                prefixes.Add(p);
            }
        }

        foreach (string p in srcIgnorable.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (dstRoot.GetNamespaceOfPrefix(p) is not null)
            {
                prefixes.Add(p);
            }
        }

        if (prefixes.Count > 0)
        {
            dstRoot.SetAttributeValue(mc + "Ignorable", string.Join(' ', prefixes));
        }
    }

    internal static void EnsureTemplateDocumentRelationship(Templates.TemplatePackage pkg, string relType, string target)
    {
        XDocument rels = pkg.GetOrCreateRels("word/document.xml");
        bool exists = false;
        foreach (XElement rel in rels.Descendants())
        {
            if (rel.Name.LocalName == "Relationship" &&
                string.Equals((string?)rel.Attribute("Type"), relType, StringComparison.Ordinal) &&
                string.Equals((string?)rel.Attribute("Target"), target, StringComparison.OrdinalIgnoreCase))
            {
                exists = true;
                break;
            }
        }

        if (!exists)
        {
            pkg.AddRelationship("word/document.xml", relType, target);
        }
    }

    private static XDocument BuildSettingsXml(bool displayBackgroundShape, bool updateFields)
    {
        var root = new XElement(W + "settings",
            new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName));

        if (displayBackgroundShape)
        {
            root.Add(new XElement(W + "displayBackgroundShape"));
        }

        if (updateFields)
        {
            root.Add(new XElement(W + "updateFields", new XAttribute(W + "val", "true")));
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    private static XDocument BuildFootnotesXml(List<(int Id, string Text)> footnotes)
    {
        var root = new XElement(W + "footnotes",
            new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName),
            new XElement(W + "footnote",
                new XAttribute(W + "type", "separator"),
                new XAttribute(W + "id", "-1"),
                new XElement(W + "p",
                    new XElement(W + "pPr",
                        new XElement(W + "spacing",
                            new XAttribute(W + "after", "0"),
                            new XAttribute(W + "line", "240"),
                            new XAttribute(W + "lineRule", "auto"))),
                    new XElement(W + "r", new XElement(W + "separator")))),
            new XElement(W + "footnote",
                new XAttribute(W + "type", "continuationSeparator"),
                new XAttribute(W + "id", "0"),
                new XElement(W + "p",
                    new XElement(W + "pPr",
                        new XElement(W + "spacing",
                            new XAttribute(W + "after", "0"),
                            new XAttribute(W + "line", "240"),
                            new XAttribute(W + "lineRule", "auto"))),
                    new XElement(W + "r", new XElement(W + "continuationSeparator")))));

        foreach ((int id, string text) in footnotes)
        {
            string clean = OoxmlXmlSecurity.StripInvalidXmlChars(text);
            root.Add(new XElement(W + "footnote",
                new XAttribute(W + "id", id.ToString(CultureInfo.InvariantCulture)),
                new XElement(W + "p",
                    new XElement(W + "pPr",
                        new XElement(W + "pStyle", new XAttribute(W + "val", "FootnoteText"))),
                    new XElement(W + "r",
                        new XElement(W + "rPr",
                            new XElement(W + "rStyle", new XAttribute(W + "val", "FootnoteReference"))),
                        new XElement(W + "footnoteRef")),
                    new XElement(W + "r",
                        new XElement(W + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), " " + clean)))));
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    private static XDocument BuildCommentsXml(List<(int Id, string Author, string Initials, DateTime DateUtc, string Text)> comments)
    {
        var root = new XElement(W + "comments",
            new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName));

        foreach ((int id, string author, string initials, DateTime dateUtc, string text) in comments)
        {
            string clean = OoxmlXmlSecurity.StripInvalidXmlChars(text);
            var t = new XElement(W + "t", clean);
            if (clean.Length > 0 && (char.IsWhiteSpace(clean[0]) || char.IsWhiteSpace(clean[^1])))
            {
                t.Add(new XAttribute(XNamespace.Xml + "space", "preserve"));
            }

            root.Add(new XElement(W + "comment",
                new XAttribute(W + "id", id.ToString(CultureInfo.InvariantCulture)),
                new XAttribute(W + "author", author),
                new XAttribute(W + "date", dateUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)),
                new XAttribute(W + "initials", initials),
                new XElement(W + "p",
                    new XElement(W + "pPr",
                        new XElement(W + "pStyle", new XAttribute(W + "val", "CommentText"))),
                    new XElement(W + "r",
                        new XElement(W + "rPr",
                            new XElement(W + "rStyle", new XAttribute(W + "val", "CommentReference"))),
                        new XElement(W + "annotationRef")),
                    new XElement(W + "r", t))));
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }
}
