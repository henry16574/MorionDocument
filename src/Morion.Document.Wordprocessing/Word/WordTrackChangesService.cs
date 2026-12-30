using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Templates;

namespace Morion.Document.Word;

/// <summary>
/// Native ECMA-376 WordprocessingML Track Changes (<c>w:ins</c> / <c>w:del</c> / <c>w:moveFrom</c> / <c>w:moveTo</c> / <c>*PrChange</c>)
/// service supporting structured revision reading, tracked paragraph change recording with deterministic unique <c>w:id</c>s,
/// granular per-revision accept/reject decisions, and bulk accept-all / reject-all resolution.
/// </summary>
internal static partial class WordTrackChangesService
{
    private static readonly XNamespace W = WordStylesWriter.W;
    private const string MainPartPath = "word/document.xml";
    private const string SettingsPartPath = "word/settings.xml";
    private const string RelSettings = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/settings";
    private const string SettingsContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.settings+xml";

    public static IReadOnlyList<WordTrackedRevision> ReadRevisions(byte[] docxBytes)
    {
        ArgumentNullException.ThrowIfNull(docxBytes);
        TemplatePackage package = TemplatePackage.Open(docxBytes, MainPartPath);
        XDocument doc = package.GetRequiredXml(MainPartPath);
        XElement body = doc.Root?.Element(W + "body")
            ?? throw new InvalidDataException("word/document.xml is missing <w:body>.");

        var revisions = new List<WordTrackedRevision>();
        int bodyParagraphIndex = 0;
        int fallbackIdCounter = 1;
        WalkContainerForRevisions(body, isTopLevelBody: true, ref bodyParagraphIndex, ref fallbackIdCounter, revisions);
        if (body.Element(W + "sectPr") is { } trailingSectPr)
        {
            CollectPropertyChangeElement(trailingSectPr, "sectPrChange", paragraphIndex: -1, string.Empty, ref fallbackIdCounter, revisions);
        }

        int unusedIdx = 0;
        foreach (XElement storyRoot in EnumerateSecondaryStoryRoots(package))
        {
            WalkContainerForRevisions(storyRoot, isTopLevelBody: false, ref unusedIdx, ref fallbackIdCounter, revisions);
        }

        return revisions;
    }

    public static byte[] RecordTrackedParagraphChange(
        byte[] docxBytes,
        int paragraphIndex,
        string newText,
        string author,
        DateTimeOffset timestampUtc)
    {
        ArgumentNullException.ThrowIfNull(docxBytes);
        ArgumentNullException.ThrowIfNull(newText);
        ArgumentException.ThrowIfNullOrWhiteSpace(author);

        TemplatePackage package = TemplatePackage.Open(docxBytes, MainPartPath);
        XDocument doc = package.GetRequiredXml(MainPartPath);
        XElement body = doc.Root?.Element(W + "body")
            ?? throw new InvalidDataException("word/document.xml is missing <w:body>.");

        var bodyParagraphs = new List<XElement>();
        CollectBodyParagraphs(body, bodyParagraphs);

        if ((uint)paragraphIndex >= (uint)bodyParagraphs.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(paragraphIndex),
                paragraphIndex,
                string.Create(CultureInfo.InvariantCulture, $"Paragraph index {paragraphIndex} is out of range (paragraph count: {bodyParagraphs.Count})."));
        }

        XElement targetP = bodyParagraphs[paragraphIndex];
        string safeNewText = OoxmlXmlSecurity.StripInvalidXmlChars(newText);
        int nextId = FindMaxWordId(package) + 1;
        string safeAuthor = OoxmlXmlSecurity.StripInvalidXmlChars(author.Trim());
        string dateStr = timestampUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

        if (TryRecordTrackedChangePreservingInlineWrappers(targetP, safeNewText, ref nextId, safeAuthor, dateStr, out bool wrapperChanged))
        {
            if (wrapperChanged)
            {
                EnsureTrackRevisionsSetting(package);
            }

            return package.ToBytes();
        }

        List<XElement> directBaselineChildren = [];
        List<XElement> baselineRuns = [];
        List<XElement> existingInsertions = [];
        List<XElement> allVisibleRuns = [];
        CollectActiveInlineElements(targetP, directBaselineChildren, baselineRuns, existingInsertions, allVisibleRuns);

        string oldText = ExtractVisibleText(allVisibleRuns);
        if (string.Equals(oldText, safeNewText, StringComparison.Ordinal))
        {
            return package.ToBytes();
        }

        XElement? templateRPr = allVisibleRuns.Select(r => r.Element(W + "rPr")).FirstOrDefault(rPr => rPr is not null);

        // 1. Convert any previously unaccepted <w:ins> elements in-place by wrapping their active runs into a nested <w:del>
        // inside that <w:ins>, so RejectAll discards the intermediate <w:ins> while AcceptAll discards the nested <w:del>.
        foreach (XElement insContainer in existingInsertions)
        {
            WrapActiveRunsInsideInsertionAsDeletion(insContainer, ref nextId, safeAuthor, dateStr);
        }

        // 2. Wrap baseline (non-tracked) direct inline children into a top-level <w:del>.
        foreach (XElement child in directBaselineChildren)
        {
            child.Remove();
        }

        string baselineText = ExtractVisibleText(baselineRuns);
        if (baselineRuns.Count > 0 && (baselineText.Length > 0 || baselineRuns.Any(r => r.Elements().Any(e => e.Name.LocalName == "instrText"))))
        {
            var delElem = new XElement(W + "del",
                new XAttribute(W + "id", (nextId++).ToString(CultureInfo.InvariantCulture)),
                new XAttribute(W + "author", safeAuthor),
                new XAttribute(W + "date", dateStr));

            foreach (XElement origRun in baselineRuns)
            {
                XElement delRun = ConvertRunToDeletionRun(origRun);
                if (delRun.Elements().Any(e => e.Name != W + "rPr"))
                {
                    delElem.Add(delRun);
                }
            }

            if (delElem.HasElements)
            {
                if (existingInsertions.Count > 0 && existingInsertions[0].Parent == targetP)
                {
                    existingInsertions[0].AddBeforeSelf(delElem);
                }
                else
                {
                    targetP.Add(delElem);
                }
            }
        }

        if (safeNewText.Length > 0)
        {
            var insElem = new XElement(W + "ins",
                new XAttribute(W + "id", (nextId++).ToString(CultureInfo.InvariantCulture)),
                new XAttribute(W + "author", safeAuthor),
                new XAttribute(W + "date", dateStr),
                BuildTextRunElement(safeNewText, templateRPr));
            targetP.Add(insElem);
        }

        EnsureTrackRevisionsSetting(package);
        return package.ToBytes();
    }

    public static byte[] ApplyDecisions(byte[] docxBytes, IReadOnlyList<WordRevisionDecision> decisions)
    {
        ArgumentNullException.ThrowIfNull(docxBytes);
        ArgumentNullException.ThrowIfNull(decisions);

        if (decisions.Count == 0)
        {
            _ = TemplatePackage.Open(docxBytes, MainPartPath);
            return (byte[])docxBytes.Clone();
        }

        var decisionMap = new Dictionary<string, bool>(decisions.Count, StringComparer.Ordinal);
        for (int i = 0; i < decisions.Count; i++)
        {
            WordRevisionDecision? d = decisions[i];
            if (d is null)
                throw new ArgumentException($"Revision decision at index {i} cannot be null.", nameof(decisions));
            if (string.IsNullOrWhiteSpace(d.RevisionId))
                throw new ArgumentException($"Revision decision at index {i} has an empty RevisionId.", nameof(decisions));

            decisionMap[d.RevisionId.Trim()] = d.Accept;
        }

        TemplatePackage package = TemplatePackage.Open(docxBytes, MainPartPath);
        XDocument doc = package.GetRequiredXml(MainPartPath);
        XElement body = doc.Root?.Element(W + "body")
            ?? throw new InvalidDataException("word/document.xml is missing <w:body>.");

        Func<string, bool?> resolver = id => decisionMap.TryGetValue(id, out bool accept) ? accept : null;
        ApplyDecisionsToElement(body, resolver);
        foreach (XElement storyRoot in EnumerateSecondaryStoryRoots(package))
        {
            ApplyDecisionsToElement(storyRoot, resolver);
        }

        return package.ToBytes();
    }

    public static byte[] AcceptAll(byte[] docxBytes) => ResolveAll(docxBytes, accept: true);

    public static byte[] RejectAll(byte[] docxBytes) => ResolveAll(docxBytes, accept: false);

    private static byte[] ResolveAll(byte[] docxBytes, bool accept)
    {
        ArgumentNullException.ThrowIfNull(docxBytes);
        TemplatePackage package = TemplatePackage.Open(docxBytes, MainPartPath);
        XDocument doc = package.GetRequiredXml(MainPartPath);
        XElement body = doc.Root?.Element(W + "body")
            ?? throw new InvalidDataException("word/document.xml is missing <w:body>.");

        ApplyDecisionsToElement(body, _ => accept);
        foreach (XElement storyRoot in EnumerateSecondaryStoryRoots(package))
        {
            ApplyDecisionsToElement(storyRoot, _ => accept);
        }

        return package.ToBytes();
    }

    private static IEnumerable<XElement> EnumerateSecondaryStoryRoots(TemplatePackage package)
    {
        foreach (KeyValuePair<string, XDocument> kvp in package.XmlParts)
        {
            XElement? root = kvp.Value.Root;
            if (root is null) continue;

            if ((kvp.Key.StartsWith("word/header", StringComparison.OrdinalIgnoreCase) ||
                 kvp.Key.StartsWith("word/footer", StringComparison.OrdinalIgnoreCase)) &&
                kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            {
                yield return root;
            }
            else if (string.Equals(kvp.Key, "word/footnotes.xml", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(kvp.Key, "word/endnotes.xml", StringComparison.OrdinalIgnoreCase))
            {
                foreach (XElement note in root.Elements())
                {
                    string? noteType = GetLocalAttr(note, "type");
                    if (noteType is "separator" or "continuationSeparator" or "continuationNotice") continue;
                    yield return note;
                }
            }
            else if (string.Equals(kvp.Key, "word/comments.xml", StringComparison.OrdinalIgnoreCase))
            {
                foreach (XElement comment in root.Elements().Where(e => e.Name.LocalName == "comment"))
                {
                    yield return comment;
                }
            }
        }
    }

    private static void WalkContainerForRevisions(
        XElement container,
        bool isTopLevelBody,
        ref int bodyParagraphIndex,
        ref int fallbackIdCounter,
        List<WordTrackedRevision> revisions)
    {
        foreach (XElement child in container.Elements())
        {
            switch (child.Name.LocalName)
            {
                case "p":
                    int pIdx = isTopLevelBody ? bodyParagraphIndex++ : -1;
                    CollectParagraphRevisions(child, pIdx, ref fallbackIdCounter, revisions);
                    break;
                case "tbl":
                    WalkTableForRevisions(child, ref fallbackIdCounter, revisions);
                    break;
                case "sdt":
                    XElement? sdtContent = child.Elements().FirstOrDefault(e => e.Name.LocalName == "sdtContent");
                    if (sdtContent is not null)
                    {
                        WalkContainerForRevisions(sdtContent, isTopLevelBody, ref bodyParagraphIndex, ref fallbackIdCounter, revisions);
                    }
                    break;
                case "customXml":
                    WalkContainerForRevisions(child, isTopLevelBody, ref bodyParagraphIndex, ref fallbackIdCounter, revisions);
                    break;
            }
        }
    }

    private static void WalkTableForRevisions(
        XElement tbl,
        ref int fallbackIdCounter,
        List<WordTrackedRevision> revisions)
    {
        if (tbl.Element(W + "tblPr") is { } tblPr)
        {
            CollectPropertyChangeElement(tblPr, "tblPrChange", paragraphIndex: -1, string.Empty, ref fallbackIdCounter, revisions);
        }

        if (tbl.Element(W + "tblGrid") is { } tblGrid)
        {
            CollectPropertyChangeElement(tblGrid, "tblGridChange", paragraphIndex: -1, string.Empty, ref fallbackIdCounter, revisions);
        }

        int unusedBodyIdx = 0;
        foreach (XElement tr in tbl.Elements().Where(e => e.Name.LocalName == "tr"))
        {
            XElement? trPr = tr.Elements().FirstOrDefault(e => e.Name.LocalName == "trPr");
            if (trPr is not null)
            {
                foreach (XElement rowRev in trPr.Elements().Where(IsTableRowTrackChangeElement))
                {
                    bool isIns = rowRev.Name.LocalName == "ins";
                    string id = GetLocalAttr(rowRev, "id")
                        ?? string.Create(CultureInfo.InvariantCulture, $"rev-{fallbackIdCounter++}");
                    string author = GetLocalAttr(rowRev, "author") ?? string.Empty;
                    DateTimeOffset dateUtc = ParseUtcDateOffset(GetLocalAttr(rowRev, "date"));
                    string rowText = isIns ? ExtractInsertionText(tr) : ExtractDeletionText(tr);

                    revisions.Add(new WordTrackedRevision(
                        id,
                        isIns ? WordRevisionKind.Insertion : WordRevisionKind.Deletion,
                        -1,
                        rowText,
                        author,
                        dateUtc));
                }

                CollectPropertyChangeElement(trPr, "trPrChange", paragraphIndex: -1, string.Empty, ref fallbackIdCounter, revisions);
            }

            foreach (XElement tc in tr.Elements().Where(e => e.Name.LocalName == "tc"))
            {
                XElement? tcPr = tc.Elements().FirstOrDefault(e => e.Name.LocalName == "tcPr");
                if (tcPr is not null)
                {
                    foreach (XElement cellRev in tcPr.Elements().Where(IsTableCellTrackChangeElement))
                    {
                        bool isCellIns = cellRev.Name.LocalName != "cellDel";
                        string id = GetLocalAttr(cellRev, "id")
                            ?? string.Create(CultureInfo.InvariantCulture, $"rev-{fallbackIdCounter++}");
                        string author = GetLocalAttr(cellRev, "author") ?? string.Empty;
                        DateTimeOffset dateUtc = ParseUtcDateOffset(GetLocalAttr(cellRev, "date"));
                        string cellText = isCellIns ? ExtractInsertionText(tc) : ExtractDeletionText(tc);

                        revisions.Add(new WordTrackedRevision(
                            id,
                            isCellIns ? WordRevisionKind.Insertion : WordRevisionKind.Deletion,
                            -1,
                            cellText,
                            author,
                            dateUtc));
                    }

                    CollectPropertyChangeElement(tcPr, "tcPrChange", paragraphIndex: -1, string.Empty, ref fallbackIdCounter, revisions);
                }

                WalkContainerForRevisions(tc, isTopLevelBody: false, ref unusedBodyIdx, ref fallbackIdCounter, revisions);
            }
        }
    }

    private static void CollectParagraphRevisions(
        XElement paragraphEl,
        int paragraphIndex,
        ref int fallbackIdCounter,
        List<WordTrackedRevision> revisions)
    {
        if (paragraphEl.Name.LocalName == "p" && paragraphEl.Element(W + "pPr") is { } pPr)
        {
            if (pPr.Element(W + "rPr") is { } pMarkRPr)
            {
                foreach (XElement markRev in pMarkRPr.Elements())
                {
                    if (markRev.Name == W + "ins" || markRev.Name == W + "del")
                    {
                        bool isInsMark = markRev.Name.LocalName == "ins";
                        string id = GetLocalAttr(markRev, "id")
                            ?? string.Create(CultureInfo.InvariantCulture, $"rev-{fallbackIdCounter++}");
                        string author = GetLocalAttr(markRev, "author") ?? string.Empty;
                        DateTimeOffset dateUtc = ParseUtcDateOffset(GetLocalAttr(markRev, "date"));
                        revisions.Add(new WordTrackedRevision(
                            id,
                            isInsMark ? WordRevisionKind.ParagraphMarkInsertion : WordRevisionKind.ParagraphMarkDeletion,
                            paragraphIndex,
                            string.Empty,
                            author,
                            dateUtc,
                            isInsMark ? "pPr/rPr/ins" : "pPr/rPr/del"));
                    }
                }

                CollectPropertyChangeElement(pMarkRPr, "rPrChange", paragraphIndex, string.Empty, ref fallbackIdCounter, revisions);
            }

            CollectPropertyChangeElement(pPr, "pPrChange", paragraphIndex, string.Empty, ref fallbackIdCounter, revisions);
            if (pPr.Element(W + "sectPr") is { } inlineSectPr)
            {
                CollectPropertyChangeElement(inlineSectPr, "sectPrChange", paragraphIndex, string.Empty, ref fallbackIdCounter, revisions);
            }
        }

        foreach (XElement child in paragraphEl.Elements())
        {
            if (IsInlineTrackChangeElement(child) || IsMoveTrackChangeElement(child))
            {
                string local = child.Name.LocalName;
                WordRevisionKind kind = local switch
                {
                    "moveFrom" => WordRevisionKind.MoveFrom,
                    "moveTo" => WordRevisionKind.MoveTo,
                    "del" => WordRevisionKind.Deletion,
                    _ => WordRevisionKind.Insertion
                };
                bool isInsertLike = local is "ins" or "moveTo";
                string id = GetLocalAttr(child, "id")
                    ?? string.Create(CultureInfo.InvariantCulture, $"rev-{fallbackIdCounter++}");
                string author = GetLocalAttr(child, "author") ?? string.Empty;
                DateTimeOffset dateUtc = ParseUtcDateOffset(GetLocalAttr(child, "date"));
                string text = isInsertLike ? ExtractDirectInsertionText(child) : ExtractDeletionText(child);

                revisions.Add(new WordTrackedRevision(
                    id,
                    kind,
                    paragraphIndex,
                    text,
                    author,
                    dateUtc));

                if (isInsertLike)
                {
                    CollectParagraphRevisions(child, paragraphIndex, ref fallbackIdCounter, revisions);
                }
            }
            else if (child.Name.LocalName is "hyperlink" or "fldSimple" or "smartTag" or "sdt" or "sdtContent" or
                     "customXml" or "dir" or "bdo" or "oMathPara" or "oMath")
            {
                CollectParagraphRevisions(child, paragraphIndex, ref fallbackIdCounter, revisions);
            }
            else if (child.Name.LocalName == "r")
            {
                if (child.Element(W + "rPr") is { } rPr)
                {
                    string runText = ExtractVisibleText([child]);
                    CollectPropertyChangeElement(rPr, "rPrChange", paragraphIndex, runText, ref fallbackIdCounter, revisions);
                }

                int unusedIdx = 0;
                foreach (XElement txbx in child.Descendants(W + "txbxContent"))
                {
                    WalkContainerForRevisions(txbx, isTopLevelBody: false, ref unusedIdx, ref fallbackIdCounter, revisions);
                }
            }
        }
    }

    private static void CollectPropertyChangeElement(
        XElement parentPr,
        string changeLocalName,
        int paragraphIndex,
        string affectedText,
        ref int fallbackIdCounter,
        List<WordTrackedRevision> revisions)
    {
        foreach (XElement changeEl in parentPr.Elements(W + changeLocalName))
        {
            string id = GetLocalAttr(changeEl, "id")
                ?? string.Create(CultureInfo.InvariantCulture, $"rev-{fallbackIdCounter++}");
            string author = GetLocalAttr(changeEl, "author") ?? string.Empty;
            DateTimeOffset dateUtc = ParseUtcDateOffset(GetLocalAttr(changeEl, "date"));
            revisions.Add(new WordTrackedRevision(
                id,
                WordRevisionKind.FormatChange,
                paragraphIndex,
                affectedText,
                author,
                dateUtc,
                changeLocalName));
        }
    }

    private static void CollectBodyParagraphs(XElement container, List<XElement> paragraphs)
    {
        foreach (XElement child in container.Elements())
        {
            if (child.Name.LocalName == "p")
            {
                paragraphs.Add(child);
            }
            else if (child.Name.LocalName == "sdt")
            {
                XElement? sdtContent = child.Elements().FirstOrDefault(e => e.Name.LocalName == "sdtContent");
                if (sdtContent is not null)
                {
                    CollectBodyParagraphs(sdtContent, paragraphs);
                }
            }
            else if (child.Name.LocalName == "customXml")
            {
                CollectBodyParagraphs(child, paragraphs);
            }
        }
    }

    private static void CollectActiveInlineElements(
        XElement paragraph,
        List<XElement> directBaselineChildren,
        List<XElement> baselineRuns,
        List<XElement> existingInsertions,
        List<XElement> allVisibleRuns)
    {
        foreach (XElement child in paragraph.Elements())
        {
            switch (child.Name.LocalName)
            {
                case "r":
                    if (ExtractVisibleText([child]).Length == 0 && RunHasPreservedNonTextContent(child))
                    {
                        break;
                    }

                    directBaselineChildren.Add(child);
                    baselineRuns.Add(child);
                    allVisibleRuns.Add(child);
                    break;
                case "hyperlink":
                case "fldSimple":
                    directBaselineChildren.Add(child);
                    foreach (XElement r in EnumerateActiveRuns(child))
                    {
                        baselineRuns.Add(r);
                        allVisibleRuns.Add(r);
                    }
                    break;
                case "ins":
                case "moveTo":
                    existingInsertions.Add(child);
                    foreach (XElement r in EnumerateActiveRuns(child))
                    {
                        allVisibleRuns.Add(r);
                    }
                    break;
            }
        }
    }

    private static IEnumerable<XElement> EnumerateActiveRuns(XElement container)
    {
        foreach (XElement child in container.Elements())
        {
            if (child.Name.LocalName is "del" or "moveFrom")
            {
                continue;
            }

            if (child.Name.LocalName == "r")
            {
                yield return child;
            }
            else
            {
                foreach (XElement nested in EnumerateActiveRuns(child))
                {
                    yield return nested;
                }
            }
        }
    }

    private static void WrapActiveRunsInsideInsertionAsDeletion(
        XElement insContainer,
        ref int nextId,
        string safeAuthor,
        string dateStr)
    {
        List<XElement> activeRuns = EnumerateActiveRuns(insContainer).ToList();
        if (activeRuns.Count == 0)
        {
            return;
        }

        var nestedDel = new XElement(W + "del",
            new XAttribute(W + "id", (nextId++).ToString(CultureInfo.InvariantCulture)),
            new XAttribute(W + "author", safeAuthor),
            new XAttribute(W + "date", dateStr));

        foreach (XElement run in activeRuns)
        {
            XElement delRun = ConvertRunToDeletionRun(run);
            if (delRun.Elements().Any(e => e.Name != W + "rPr"))
            {
                nestedDel.Add(delRun);
            }
        }

        foreach (XElement child in insContainer.Elements().Where(e => e.Name.LocalName is not ("del" or "moveFrom")).ToList())
        {
            child.Remove();
        }

        if (nestedDel.HasElements)
        {
            insContainer.Add(nestedDel);
        }
    }

    private static XElement ConvertRunToDeletionRun(XElement origRun)
    {
        var newRun = new XElement(W + "r");
        foreach (XElement child in origRun.Elements())
        {
            if (child.Name.LocalName == "t")
            {
                var delText = new XElement(W + "delText");
                TemplateXmlHelpers.SetTextPreservingWhitespace(delText, child.Value);
                newRun.Add(delText);
            }
            else if (child.Name.LocalName == "instrText")
            {
                var delInstr = new XElement(W + "delInstrText");
                TemplateXmlHelpers.SetTextPreservingWhitespace(delInstr, child.Value);
                newRun.Add(delInstr);
            }
            else
            {
                newRun.Add(new XElement(child));
            }
        }
        return newRun;
    }

    private static XElement BuildTextRunElement(string text, XElement? templateRPr)
    {
        var run = new XElement(W + "r");
        if (templateRPr is not null)
        {
            run.Add(new XElement(templateRPr));
        }

        string normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        int start = 0;
        for (int i = 0; i < normalized.Length; i++)
        {
            char c = normalized[i];
            if (c is '\n' or '\t')
            {
                if (i > start)
                {
                    AppendTextNode(run, normalized[start..i]);
                }
                run.Add(c == '\n' ? new XElement(W + "br") : new XElement(W + "tab"));
                start = i + 1;
            }
        }

        if (start < normalized.Length || !run.Elements().Any(e => e.Name != W + "rPr"))
        {
            AppendTextNode(run, normalized[start..]);
        }

        return run;
    }

    private static void AppendTextNode(XElement run, string segment)
    {
        var t = new XElement(W + "t");
        TemplateXmlHelpers.SetTextPreservingWhitespace(t, segment);
        run.Add(t);
    }

    private static void EnsureTrackRevisionsSetting(TemplatePackage package)
    {
        if (package.XmlParts.TryGetValue(SettingsPartPath, out XDocument? settingsDoc) && settingsDoc.Root is not null)
        {
            if (settingsDoc.Root.Element(W + "trackRevisions") is null)
            {
                TemplateXmlHelpers.InsertElementInSchemaOrder(
                    settingsDoc.Root,
                    new XElement(W + "trackRevisions"),
                    WordAdvancedXmlWriter.SettingsChildOrder);
            }
        }
        else
        {
            package.XmlParts[SettingsPartPath] = new XDocument(
                new XDeclaration("1.0", "utf-8", "yes"),
                new XElement(W + "settings",
                    new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
                    new XElement(W + "trackRevisions")));
        }

        package.SetOverrideContentType(SettingsPartPath, SettingsContentType);
        XDocument rels = package.GetOrCreateRels(MainPartPath);
        bool hasRel = rels.Descendants().Any(e =>
            e.Name.LocalName == "Relationship" &&
            string.Equals((string?)e.Attribute("Type"), RelSettings, StringComparison.Ordinal));
        if (!hasRel)
        {
            package.AddRelationship(MainPartPath, RelSettings, "settings.xml");
        }
    }

    private static int FindMaxWordId(TemplatePackage package)
    {
        int maxId = 0;
        foreach (KeyValuePair<string, XDocument> kvp in package.XmlParts)
        {
            if (!kvp.Key.StartsWith("word/", StringComparison.OrdinalIgnoreCase) ||
                !kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                kvp.Value.Root is null)
            {
                continue;
            }

            foreach (XElement el in kvp.Value.Root.Descendants())
            {
                string? rawId = GetLocalAttr(el, "id");
                if (rawId is not null &&
                    int.TryParse(rawId, NumberStyles.Integer, CultureInfo.InvariantCulture, out int idVal) &&
                    idVal > maxId)
                {
                    maxId = idVal;
                }
            }
        }
        return maxId;
    }
}
