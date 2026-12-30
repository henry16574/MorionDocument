using System;
using System.Collections.Generic;
using System.Text;
using Morion.Document.Charts;

namespace Morion.Document.Word;

/// <summary>
/// Specifies whether a Word cross-reference displays the target's text or page number.
/// </summary>
public enum WordCrossReferenceKind
{
    /// <summary>Represents the text member.</summary>
    Text = 0,
    /// <summary>Represents the page number member.</summary>
    PageNumber = 1
}

/// <summary>
/// Specifies the break behavior for a Word document section break (<c>w:sectPr/w:type</c>).
/// </summary>
public enum WordSectionBreakType
{
    /// <summary>Represents the next page member.</summary>
    NextPage = 0,
    /// <summary>Represents the continuous member.</summary>
    Continuous = 1,
    /// <summary>Represents the even page member.</summary>
    EvenPage = 2,
    /// <summary>Represents the odd page member.</summary>
    OddPage = 3
}

/// <summary>
/// Represents a manually authored entry inside a <see cref="WordTocDisplayMode.StaticContent"/> Table of Contents.
/// </summary>
public sealed record WordTocStaticItem(
    string Title,
    int HeadingLevel = 1,
    int PageNumber = 1,
    string SummaryContent = "");

internal sealed record WordTocBlock(
    string Title,
    int MaxLevel,
    bool ShowPageNumbers = true,
    bool UseDottedLeader = true,
    WordTocDisplayMode DisplayMode = WordTocDisplayMode.IndexOnly,
    IReadOnlyList<WordTocStaticItem>? StaticItems = null) : WordBlock;

internal sealed record WordSectionBreakBlock(
    WordPageSetup PreviousSectionSetup,
    WordSectionBreakType BreakType,
    WordSectionHeadersFooters? PreviousSectionHeadersFooters = null) : WordBlock;

internal sealed record WordChartBlock(
    ChartBuilder Chart,
    double WidthInches,
    double HeightInches,
    TextAlignment Alignment,
    string? Caption,
    bool EmbedWorkbook = false) : WordBlock;

internal sealed class WordBuildContext
{
    private readonly OpcPackageWriter? _package;
    private readonly Morion.Document.Templates.TemplatePackage? _templatePackage;

    public WordBuildContext(OpcPackageWriter package, WordDocumentBuilder document)
    {
        _package = package ?? throw new ArgumentNullException(nameof(package));
        Document = document;
        ReserveExplicitCommentIds(document);
    }

    public WordBuildContext(Morion.Document.Templates.TemplatePackage templatePackage, WordDocumentBuilder document)
    {
        _templatePackage = templatePackage ?? throw new ArgumentNullException(nameof(templatePackage));
        Document = document;
        InitializeCountersFromTemplatePackage(templatePackage);
        ReserveExplicitCommentIds(document);
    }

    public OpcPackageWriter Package => _package ?? throw new InvalidOperationException("WordBuildContext is backed by a TemplatePackage, not an OpcPackageWriter.");
    public Morion.Document.Templates.TemplatePackage? TemplatePackage => _templatePackage;
    public WordDocumentBuilder Document { get; }
    public string CurrentPartPath { get; set; } = "word/document.xml";
    public bool IsHeaderOrFooterPart =>
        CurrentPartPath.StartsWith("word/header", StringComparison.OrdinalIgnoreCase) ||
        CurrentPartPath.StartsWith("word/footer", StringComparison.OrdinalIgnoreCase);
    public bool IsNoteOrCommentPart =>
        string.Equals(CurrentPartPath, "word/footnotes.xml", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(CurrentPartPath, "word/endnotes.xml", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(CurrentPartPath, "word/comments.xml", StringComparison.OrdinalIgnoreCase);
    public bool DisallowsNestedAnnotations => IsHeaderOrFooterPart || IsNoteOrCommentPart;
    public bool NeedsUpdateFields { get; set; }
    public bool HasEvenAndOddHeaders { get; set; }
    public int NextBookmarkId { get; set; } = 1;
    public int NextFootnoteId { get; set; } = 1;
    public int NextEndnoteId { get; set; } = 1;
    public int NextCommentId { get; set; } = 1;
    public int NextSdtId { get; set; } = 100001;
    public int ChartCounter { get; set; }
    public int ExtendedChartCounter { get; set; }
    public int DiagramCounter { get; set; }
    public int ChartDrawingCounter { get; set; }
    public int EmbeddedWorkbookCounter { get; set; }
    public int PrinterSettingsCounter { get; set; }
    public int EmbeddedFontCounter { get; set; }
    public int AltChunkCounter { get; set; }
    public uint DocPrId { get; set; } = 1;
    public uint NextParaIdSeed { get; set; } = 0x1A2B3C40u;
    public uint NextDurableIdSeed { get; set; } = 0x11223340u;
    public bool HasModernComments { get; set; }

    private HashSet<string>? _allocatedBookmarkNames;
    private HashSet<string>? _partsNeedingRelNamespace;
    private HashSet<int>? _allocatedCommentIds;
    private HashSet<int>? _reservedCommentIds;
    private Dictionary<int, int>? _requestedToActualCommentId;
    private HashSet<string>? _usedParaIds;
    private HashSet<string>? _usedDurableIds;
    private Dictionary<int, string>? _commentIdToParaId;
    private List<(int Id, string Text)>? _footnotes;
    private List<(int Id, string Text)>? _endnotes;
    private List<WordRichNoteEntry>? _richFootnotes;
    private List<WordRichNoteEntry>? _richEndnotes;
    private List<(int Id, string Author, string Initials, DateTime DateUtc, string Text)>? _comments;
    private List<WordRichCommentEntry>? _richComments;

    public HashSet<string> AllocatedBookmarkNames => _allocatedBookmarkNames ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> PartsNeedingRelNamespace => _partsNeedingRelNamespace ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public Dictionary<int, string> CommentIdToParaId => _commentIdToParaId ??= new Dictionary<int, string>();
    public List<(int Id, string Text)> Footnotes => _footnotes ??= new List<(int Id, string Text)>();
    public List<(int Id, string Text)> Endnotes => _endnotes ??= new List<(int Id, string Text)>();
    public List<WordRichNoteEntry> RichFootnotes => _richFootnotes ??= new List<WordRichNoteEntry>();
    public List<WordRichNoteEntry> RichEndnotes => _richEndnotes ??= new List<WordRichNoteEntry>();
    public List<(int Id, string Author, string Initials, DateTime DateUtc, string Text)> Comments =>
        _comments ??= new List<(int Id, string Author, string Initials, DateTime DateUtc, string Text)>();
    public List<WordRichCommentEntry> RichComments => _richComments ??= new List<WordRichCommentEntry>();

    public bool HasPartsNeedingRelNamespace => _partsNeedingRelNamespace is { Count: > 0 };
    public bool HasFootnotes => _footnotes is { Count: > 0 } || _richFootnotes is { Count: > 0 };
    public bool HasEndnotes => _endnotes is { Count: > 0 } || _richEndnotes is { Count: > 0 };
    public bool HasComments => _comments is { Count: > 0 } || _richComments is { Count: > 0 };

    public void ReserveCommentId(int id)
    {
        if (id > 0)
        {
            (_reservedCommentIds ??= new HashSet<int>()).Add(id);
        }
    }

    public void ReserveExplicitCommentIdsFromParagraph(WordParagraphBuilder p)
    {
        if (p.HasSinglePlainText || p.HasNoRuns)
        {
            return;
        }

        if (p.HasSingleRun)
        {
            WordRunBuilder? single = p.SingleRun;
            if (single is { Kind: WordRunKind.RichCommentRange, ExplicitCommentId: int explicitId })
            {
                ReserveCommentId(explicitId);
            }

            return;
        }

        List<WordRunBuilder> runs = p.Runs;
        for (int i = 0; i < runs.Count; i++)
        {
            WordRunBuilder run = runs[i];
            if (run.Kind == WordRunKind.RichCommentRange && run.ExplicitCommentId.HasValue)
            {
                ReserveCommentId(run.ExplicitCommentId.Value);
            }
        }
    }

    private void ReserveExplicitCommentIds(WordDocumentBuilder doc)
    {
        List<WordBlock> blocks = doc.Blocks;
        for (int i = 0; i < blocks.Count; i++)
        {
            switch (blocks[i])
            {
                case WordParagraphBlock pb:
                    ReserveExplicitCommentIdsFromParagraph(pb.Paragraph);
                    break;
                case WordTableBlock tb:
                    ReserveExplicitCommentIdsFromTable(tb.Table);
                    break;
                case WordContentControlBlock cb:
                    ReserveExplicitCommentIdsFromParagraphList(cb.Control.RichParagraphs);
                    ReserveExplicitCommentIdsFromParagraphList(cb.Control.RepeatingItemParagraphs);
                    break;
                case WordDrawingShapeBlock sb:
                    ReserveExplicitCommentIdsFromParagraphList(sb.Shape.Paragraphs);
                    break;
                case WordDrawingShapeGroupBlock gb:
                    for (int s = 0; s < gb.Group.Shapes.Count; s++)
                    {
                        ReserveExplicitCommentIdsFromParagraphList(gb.Group.Shapes[s].Paragraphs);
                    }
                    break;
            }
        }
    }

    private void ReserveExplicitCommentIdsFromParagraphList(IReadOnlyList<WordParagraphBuilder> paragraphs)
    {
        for (int i = 0; i < paragraphs.Count; i++)
        {
            ReserveExplicitCommentIdsFromParagraph(paragraphs[i]);
        }
    }

    private void ReserveExplicitCommentIdsFromTable(WordTableBuilder table)
    {
        List<WordTableRowBuilder> rows = table.Rows;
        for (int r = 0; r < rows.Count; r++)
        {
            if (rows[r].HasPlainCellsOnly)
            {
                continue;
            }

            List<WordTableCellBuilder> cells = rows[r].Cells;
            for (int c = 0; c < cells.Count; c++)
            {
                WordTableCellBuilder cell = cells[c];
                ReserveExplicitCommentIdsFromParagraphList(cell.Paragraphs);
                if (cell.OrderedBlocks is { Count: > 0 } ordered)
                {
                    for (int b = 0; b < ordered.Count; b++)
                    {
                        if (ordered[b] is WordTableBuilder nestedTable)
                        {
                            ReserveExplicitCommentIdsFromTable(nestedTable);
                        }
                    }
                }
            }
        }
    }

    public int AllocateCommentId(int? preferredId = null)
    {
        _allocatedCommentIds ??= new HashSet<int>();
        if (preferredId.HasValue && preferredId.Value > 0 && _allocatedCommentIds.Add(preferredId.Value))
        {
            _reservedCommentIds?.Remove(preferredId.Value);
            if (preferredId.Value >= NextCommentId)
            {
                NextCommentId = preferredId.Value + 1;
            }

            return preferredId.Value;
        }

        while (_allocatedCommentIds.Contains(NextCommentId) ||
               (_reservedCommentIds is not null && _reservedCommentIds.Contains(NextCommentId)))
        {
            NextCommentId++;
        }

        int allocated = NextCommentId++;
        _allocatedCommentIds.Add(allocated);
        return allocated;
    }

    public void RecordRequestedCommentIdMapping(int requestedId, int actualId)
    {
        if (requestedId > 0 && actualId > 0)
        {
            (_requestedToActualCommentId ??= new Dictionary<int, int>())[requestedId] = actualId;
        }
    }

    public int ResolveMappedCommentId(int requestedOrActualId) =>
        _requestedToActualCommentId is not null &&
        _requestedToActualCommentId.TryGetValue(requestedOrActualId, out int mapped)
            ? mapped
            : requestedOrActualId;

    public string AllocateParaId()
    {
        while (true)
        {
            string candidate = (++NextParaIdSeed).ToString("X8", System.Globalization.CultureInfo.InvariantCulture);
            if (_usedParaIds is null || _usedParaIds.Add(candidate))
            {
                return candidate;
            }
        }
    }

    public string AllocateDurableId()
    {
        while (true)
        {
            string candidate = (++NextDurableIdSeed).ToString("X8", System.Globalization.CultureInfo.InvariantCulture);
            if (_usedDurableIds is null || _usedDurableIds.Add(candidate))
            {
                return candidate;
            }
        }
    }

    public string AllocateUniqueBookmarkName(string rawName)
    {
        string baseName = WordAdvancedHelper.SanitizeBookmarkName(rawName);
        if (AllocatedBookmarkNames.Add(baseName))
        {
            return baseName;
        }

        int suffix = 2;
        while (true)
        {
            string suffixText = "_" + suffix.ToString(System.Globalization.CultureInfo.InvariantCulture);
            int maxPrefix = Math.Max(1, 40 - suffixText.Length);
            string candidate = (baseName.Length > maxPrefix ? baseName[..maxPrefix] : baseName) + suffixText;
            if (AllocatedBookmarkNames.Add(candidate))
            {
                return candidate;
            }

            suffix++;
        }
    }

    public void AddChartPart(string chartPartPath, System.Xml.Linq.XDocument chartXml)
    {
        const string chartCt = "application/vnd.openxmlformats-officedocument.drawingml.chart+xml";
        if (_package is not null)
        {
            _package.AddXmlPart(chartPartPath, chartXml, chartCt);
        }
        else
        {
            _templatePackage!.XmlParts[chartPartPath] = chartXml;
            _templatePackage.SetOverrideContentType(chartPartPath, chartCt);
        }
    }

    public string AddRelationshipOnCurrentPart(string relType, string target, bool isExternal = false)
    {
        string part = string.IsNullOrEmpty(CurrentPartPath) ? "word/document.xml" : CurrentPartPath;
        PartsNeedingRelNamespace.Add(part);
        return _package is not null
            ? _package.AddRelationship(part, relType, target, isExternal)
            : _templatePackage!.AddRelationship(part, relType, target, isExternal);
    }

    private void InitializeCountersFromTemplatePackage(Morion.Document.Templates.TemplatePackage pkg)
    {
        int maxBm = 0;
        int maxFn = 0;
        int maxEn = 0;
        int maxCm = 0;
        int maxChart = 0;
        uint maxDocPr = 0;

        foreach (KeyValuePair<string, System.Xml.Linq.XDocument> kvp in pkg.XmlParts)
        {
            if (kvp.Key.StartsWith("word/charts/chart", StringComparison.OrdinalIgnoreCase) &&
                kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            {
                string stem = System.IO.Path.GetFileNameWithoutExtension(kvp.Key);
                if (int.TryParse(stem.AsSpan(5), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int cNum) && cNum > maxChart)
                {
                    maxChart = cNum;
                }
            }

            if (kvp.Value.Root is null) continue;
            foreach (System.Xml.Linq.XElement el in kvp.Value.Root.Descendants())
            {
                string local = el.Name.LocalName;
                if (local == "bookmarkStart")
                {
                    if (TryReadIntAttr(el, "id", out int bmId) && bmId > maxBm) maxBm = bmId;
                    string? bmName = ReadLocalAttr(el, "name");
                    if (!string.IsNullOrWhiteSpace(bmName)) AllocatedBookmarkNames.Add(bmName);
                }
                else if (local == "footnote" && string.Equals(kvp.Key, "word/footnotes.xml", StringComparison.OrdinalIgnoreCase))
                {
                    if (TryReadIntAttr(el, "id", out int fnId) && fnId > maxFn) maxFn = fnId;
                }
                else if (local == "endnote" && string.Equals(kvp.Key, "word/endnotes.xml", StringComparison.OrdinalIgnoreCase))
                {
                    if (TryReadIntAttr(el, "id", out int enId) && enId > maxEn) maxEn = enId;
                }
                else if (local == "comment" && string.Equals(kvp.Key, "word/comments.xml", StringComparison.OrdinalIgnoreCase))
                {
                    if (TryReadIntAttr(el, "id", out int cmId))
                    {
                        (_allocatedCommentIds ??= new HashSet<int>()).Add(cmId);
                        if (cmId > maxCm) maxCm = cmId;
                    }
                }
                else if (local is "docPr" or "cNvPr")
                {
                    string? raw = ReadLocalAttr(el, "id");
                    if (uint.TryParse(raw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out uint dpId) && dpId > maxDocPr)
                    {
                        maxDocPr = dpId;
                    }
                }

                if (kvp.Key.StartsWith("word/comments", StringComparison.OrdinalIgnoreCase))
                {
                    string? paraId = ReadLocalAttr(el, "paraId");
                    if (!string.IsNullOrWhiteSpace(paraId))
                    {
                        (_usedParaIds ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase)).Add(paraId);
                    }

                    string? parentParaId = ReadLocalAttr(el, "paraIdParent");
                    if (!string.IsNullOrWhiteSpace(parentParaId))
                    {
                        (_usedParaIds ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase)).Add(parentParaId);
                    }

                    string? durableId = ReadLocalAttr(el, "durableId");
                    if (!string.IsNullOrWhiteSpace(durableId))
                    {
                        (_usedDurableIds ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase)).Add(durableId);
                    }
                }
            }
        }

        NextBookmarkId = Math.Max(1, maxBm + 1);
        NextFootnoteId = Math.Max(1, maxFn + 1);
        NextEndnoteId = Math.Max(1, maxEn + 1);
        NextCommentId = Math.Max(1, maxCm + 1);
        ChartCounter = maxChart;
        DocPrId = maxDocPr + 1;
    }

    private static string? ReadLocalAttr(System.Xml.Linq.XElement el, string localName)
    {
        foreach (System.Xml.Linq.XAttribute attr in el.Attributes())
        {
            if (attr.Name.LocalName == localName) return attr.Value;
        }
        return null;
    }

    private static bool TryReadIntAttr(System.Xml.Linq.XElement el, string localName, out int value) =>
        int.TryParse(ReadLocalAttr(el, localName), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out value);
}

internal static class WordAdvancedHelper
{
    public static string SanitizeBookmarkName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        string cleaned = OoxmlXmlSecurity.StripInvalidXmlChars(name).Trim();
        var sb = new StringBuilder(cleaned.Length);
        foreach (char ch in cleaned)
        {
            if (char.IsLetterOrDigit(ch) || ch == '_')
            {
                sb.Append(ch);
            }
            else
            {
                sb.Append('_');
            }
        }

        if (sb.Length == 0)
        {
            sb.Append("_bm");
        }
        else if (!char.IsLetter(sb[0]) && sb[0] != '_')
        {
            sb.Insert(0, '_');
        }

        string result = sb.ToString();
        return result.Length > 40 ? result[..40] : result;
    }

    public static string ComputeInitials(string author, string? explicitInitials)
    {
        if (!string.IsNullOrWhiteSpace(explicitInitials))
        {
            string clean = OoxmlXmlSecurity.StripInvalidXmlChars(explicitInitials).Trim();
            return clean.Length > 4 ? clean[..4] : clean;
        }

        string cleanAuthor = OoxmlXmlSecurity.StripInvalidXmlChars(author).Trim();
        if (string.IsNullOrEmpty(cleanAuthor))
        {
            return "MA";
        }

        string[] parts = cleanAuthor.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var sb = new StringBuilder(4);
        foreach (string part in parts)
        {
            sb.Append(char.ToUpperInvariant(part[0]));
            if (sb.Length >= 4)
            {
                break;
            }
        }

        return sb.Length > 0 ? sb.ToString() : "MA";
    }

    public static WordPageSetup ClonePageSetup(WordPageSetup source)
    {
        var copy = new WordPageSetup();
        CopyPageSetup(source, copy);
        return copy;
    }

    public static void CopyPageSetup(WordPageSetup source, WordPageSetup target)
    {
        target.SizeInches(source.WidthInches, source.HeightInches)
              .MarginsInches(source.MarginTopInches, source.MarginRightInches, source.MarginBottomInches, source.MarginLeftInches)
              .HeaderFooterMarginsInches(source.HeaderMarginInches, source.FooterMarginInches, source.GutterMarginInches);
        if (source.Orientation == PageOrientation.Landscape)
        {
            target.Landscape();
        }
        else
        {
            target.Portrait();
        }

        target.WritingDirection = source.WritingDirection;
        target.ColumnsOptions = source.ColumnsOptions?.Clone();
        target.PageBordersOptions = source.PageBordersOptions?.Clone();
        target.PageNumberingOptions = source.PageNumberingOptions?.Clone();
        target.VerticalAlignment = source.VerticalAlignment;
        target.DifferentFirstPage = source.DifferentFirstPage;
        target.FootnotePropertiesOptions = source.FootnotePropertiesOptions?.Clone();
        target.EndnotePropertiesOptions = source.EndnotePropertiesOptions?.Clone();
        target.LineNumberingOptions = source.LineNumberingOptions?.Clone();
        target.PaperSourceOptions = source.PaperSourceOptions?.Clone();
        target.FormProtectionEnabled = source.FormProtectionEnabled;
        target.PrinterSettingsBytes = source.PrinterSettingsBytes is null ? null : (byte[])source.PrinterSettingsBytes.Clone();
    }
}
