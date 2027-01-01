using System;
using System.Collections.Generic;
using Morion.Document.Charts;
using Morion.Document.Diagrams;

namespace Morion.Document.Word;

/// <summary>
/// Represents a parsed Building Block / AutoText entry from <c>word/glossary/document.xml</c> (<c>w:docPart</c>).
/// </summary>
public sealed class WordReadGlossaryEntry
{
    /// <summary>Initializes a new instance of <see cref="WordReadGlossaryEntry"/>.</summary>
    public WordReadGlossaryEntry(
        string name,
        string? category,
        string? gallery,
        string? description,
        string? guid,
        string text,
        IReadOnlyList<WordReadParagraph> paragraphs)
    {
        Name = name;
        Category = category;
        Gallery = gallery;
        Description = description;
        Guid = guid;
        Text = text;
        Paragraphs = paragraphs;
    }

    /// <summary>Gets the Building Block name (<c>w:docPartPr/w:name/@w:val</c>).</summary>
    public string Name { get; }

    /// <summary>Gets the Building Block category (<c>w:category/w:name/@w:val</c>).</summary>
    public string? Category { get; }

    /// <summary>Gets the Building Block gallery (<c>w:category/w:gallery/@w:val</c>).</summary>
    public string? Gallery { get; }

    /// <summary>Gets the optional description (<c>w:docPartPr/w:description/@w:val</c>).</summary>
    public string? Description { get; }

    /// <summary>Gets the optional GUID identifier (<c>w:docPartPr/w:guid/@w:val</c>).</summary>
    public string? Guid { get; }

    /// <summary>Gets the concatenated plain text of paragraphs inside <c>w:docPartBody</c>.</summary>
    public string Text { get; }

    /// <summary>Gets the parsed paragraphs inside <c>w:docPartBody</c>.</summary>
    public IReadOnlyList<WordReadParagraph> Paragraphs { get; }
}

/// <summary>
/// Represents an offline Office 2021+ task parsed from <c>word/tasks.xml</c> (<c>t:Task</c>).
/// </summary>
/// <param name="TaskId">Task identifier GUID (<c>t:Task/@id</c>).</param>
/// <param name="Title">Resolved task title from <c>t:SetTitle/@title</c>.</param>
/// <param name="AuthorName">Creator attribution display name, if present.</param>
/// <param name="AuthorUserId">Creator attribution user ID, if present.</param>
/// <param name="AssigneeName">Latest assigned user display name from <c>t:Assign/@userName</c>, if present.</param>
/// <param name="AssigneeUserId">Latest assigned user ID from <c>t:Assign/@userId</c>, if present.</param>
/// <param name="PercentComplete">Latest completion percentage (<c>t:Progress/@percentComplete</c>), if present.</param>
/// <param name="StartDateUtc">Scheduled start date in UTC (<c>t:Schedule/@startDate</c>), if present.</param>
/// <param name="DueDateUtc">Scheduled due date in UTC (<c>t:Schedule/@dueDate</c>), if present.</param>
/// <param name="CommentAnchorId">Anchored comment ID (<c>t:Anchor/t:Comment/@id</c>), if present.</param>
/// <param name="Priority">Latest priority value (<c>t:Priority/@value</c>), if present.</param>
/// <param name="HistoryEventCount">Number of <c>t:Event</c> elements recorded in <c>t:History</c>.</param>
public sealed record WordReadDocumentTask(
    string TaskId,
    string? Title,
    string? AuthorName,
    string? AuthorUserId,
    string? AssigneeName,
    string? AssigneeUserId,
    int? PercentComplete,
    DateTime? StartDateUtc,
    DateTime? DueDateUtc,
    string? CommentAnchorId,
    int? Priority,
    int HistoryEventCount);

/// <summary>
/// Represents a parsed <c>w:divs/w:div</c> web layout container from <c>word/webSettings.xml</c>.
/// </summary>
/// <param name="Id">The div identifier (<c>w:div/@w:id</c>).</param>
/// <param name="MarginLeftTwips">Left margin in twips (<c>w:marLeft/@w:val</c>).</param>
/// <param name="MarginRightTwips">Right margin in twips (<c>w:marRight/@w:val</c>).</param>
/// <param name="MarginTopTwips">Top margin in twips (<c>w:marTop/@w:val</c>).</param>
/// <param name="MarginBottomTwips">Bottom margin in twips (<c>w:marBottom/@w:val</c>).</param>
/// <param name="BlockQuote">Whether <c>w:blockQuote</c> is enabled.</param>
/// <param name="BodyDiv">Whether <c>w:bodyDiv</c> is enabled.</param>
public sealed record WordReadWebDiv(
    int Id,
    int? MarginLeftTwips,
    int? MarginRightTwips,
    int? MarginTopTwips,
    int? MarginBottomTwips,
    bool BlockQuote,
    bool BodyDiv);

/// <summary>
/// Represents parsed web settings from <c>word/webSettings.xml</c> (<c>WebSettingsPart</c>).
/// </summary>
public sealed class WordReadWebSettings
{
    /// <summary>Initializes a new instance of <see cref="WordReadWebSettings"/>.</summary>
    public WordReadWebSettings(
        bool optimizeForBrowser,
        bool allowPng,
        bool? relyOnVml,
        bool doNotSaveAsSingleFile,
        bool doNotRelyOnCss,
        bool doNotOrganizeInFolder,
        bool doNotUseLongFileNames,
        string? encoding,
        int? pixelsPerInch,
        IReadOnlyList<WordReadWebDiv> divs)
    {
        OptimizeForBrowser = optimizeForBrowser;
        AllowPng = allowPng;
        RelyOnVml = relyOnVml;
        DoNotSaveAsSingleFile = doNotSaveAsSingleFile;
        DoNotRelyOnCss = doNotRelyOnCss;
        DoNotOrganizeInFolder = doNotOrganizeInFolder;
        DoNotUseLongFileNames = doNotUseLongFileNames;
        Encoding = encoding;
        PixelsPerInch = pixelsPerInch;
        Divs = divs;
    }

    /// <summary>Gets whether <c>w:optimizeForBrowser</c> is enabled.</summary>
    public bool OptimizeForBrowser { get; }

    /// <summary>Gets whether <c>w:allowPNG</c> is enabled.</summary>
    public bool AllowPng { get; }

    /// <summary>Gets the explicit <c>w:relyOnVML</c> flag, if present.</summary>
    public bool? RelyOnVml { get; }

    /// <summary>Gets whether <c>w:doNotSaveAsSingleFile</c> is enabled.</summary>
    public bool DoNotSaveAsSingleFile { get; }

    /// <summary>Gets whether <c>w:doNotRelyOnCSS</c> is enabled.</summary>
    public bool DoNotRelyOnCss { get; }

    /// <summary>Gets whether <c>w:doNotOrganizeInFolder</c> is enabled.</summary>
    public bool DoNotOrganizeInFolder { get; }

    /// <summary>Gets whether <c>w:doNotUseLongFileNames</c> is enabled.</summary>
    public bool DoNotUseLongFileNames { get; }

    /// <summary>Gets the character encoding (<c>w:encoding/@w:val</c>), if present.</summary>
    public string? Encoding { get; }

    /// <summary>Gets the target pixels per inch (<c>w:pixelsPerInch/@w:val</c>), if present.</summary>
    public int? PixelsPerInch { get; }

    /// <summary>Gets parsed <c>w:divs/w:div</c> definitions.</summary>
    public IReadOnlyList<WordReadWebDiv> Divs { get; }
}

/// <summary>
/// Represents a binary printer settings part (<c>word/printerSettings/printerSettingsN.bin</c>) referenced by a section.
/// </summary>
/// <param name="RelationshipId">The relationship identifier from <c>w:sectPr/w:printerSettings/@r:id</c>.</param>
/// <param name="PartPath">The normalized OPC package path.</param>
/// <param name="SectionIndex">The 0-based section index referencing this part, or <c>-1</c> if unreferenced in a section.</param>
/// <param name="DataBytes">The raw binary printer settings payload.</param>
public sealed record WordReadPrinterSettings(
    string RelationshipId,
    string PartPath,
    int SectionIndex,
    byte[] DataBytes);

/// <summary>
/// Represents a parsed Mail Merge recipient record from <c>word/recipientData.xml</c> (<c>w:recipientData</c>).
/// </summary>
/// <param name="Active">Whether the recipient is active (<c>w:active/@w:val</c>).</param>
/// <param name="ColumnIndex">Zero-based key column index (<c>w:column/@w:val</c>).</param>
/// <param name="UniqueTagBase64">Raw Base64 string from <c>w:uniqueTag/@w:val</c>.</param>
/// <param name="UniqueTagBytes">Decoded unique tag bytes.</param>
public sealed record WordReadMailMergeRecipient(
    bool Active,
    int ColumnIndex,
    string UniqueTagBase64,
    byte[] UniqueTagBytes);

/// <summary>
/// Represents an embedded font read from <c>word/fontTable.xml</c> + <c>word/fonts/fontN.odttf</c>,
/// automatically de-obfuscated via ECMA-376 Part 2 §14.2.7 when a <c>w:fontKey</c> GUID is present.
/// </summary>
/// <param name="FontName">Font family name (<c>w:font/@w:name</c>).</param>
/// <param name="Variant">Embedded font style variant slot.</param>
/// <param name="RelationshipId">Relationship identifier from <c>word/_rels/fontTable.xml.rels</c>.</param>
/// <param name="PartPath">Normalized OPC path of the embedded font part.</param>
/// <param name="FontKey">Parsed <c>w:fontKey</c> GUID, if present and valid.</param>
/// <param name="Subsetted">Whether <c>w:subsetted</c> is enabled.</param>
/// <param name="FontBytes">De-obfuscated raw font bytes.</param>
public sealed record WordReadEmbeddedFont(
    string FontName,
    WordEmbeddedFontVariant Variant,
    string RelationshipId,
    string PartPath,
    Guid? FontKey,
    bool Subsetted,
    byte[] FontBytes);

/// <summary>
/// Represents a parsed inline Word Smart Tag (<c>w:smartTag</c>).
/// </summary>
/// <param name="Uri">Smart Tag namespace URI (<c>w:smartTag/@w:uri</c>).</param>
/// <param name="Element">Smart Tag element name (<c>w:smartTag/@w:element</c>).</param>
/// <param name="Text">Visible text wrapped inside the Smart Tag.</param>
/// <param name="Attributes">Custom attributes parsed from <c>w:smartTagPr/w:attr</c>.</param>
public sealed record WordReadSmartTag(
    string? Uri,
    string? Element,
    string Text,
    IReadOnlyList<WordSmartTagProperty> Attributes);

/// <summary>
/// Represents parsed Cover Page Properties Custom XML (<c>http://schemas.microsoft.com/office/2006/coverPageProps</c>).
/// </summary>
/// <param name="PublishDate">Cover page publish date (<c>PublishDate</c>), if present.</param>
/// <param name="Abstract">Cover page document abstract (<c>Abstract</c>), if present.</param>
/// <param name="CompanyAddress">Company address (<c>CompanyAddress</c>), if present.</param>
/// <param name="CompanyPhone">Company phone (<c>CompanyPhone</c>), if present.</param>
/// <param name="CompanyFax">Company fax (<c>CompanyFax</c>), if present.</param>
/// <param name="CompanyEmail">Company email (<c>CompanyEmail</c>), if present.</param>
public sealed record WordReadCoverPageProperties(
    string? PublishDate,
    string? Abstract,
    string? CompanyAddress,
    string? CompanyPhone,
    string? CompanyFax,
    string? CompanyEmail);

/// <summary>
/// Represents a parsed Word SmartArt diagram (<c>word/diagrams/*</c>) read via <see cref="SmartArtXmlCodec.ReadDiagram"/>.
/// </summary>
/// <param name="DataPartPath">Normalized OPC path to the <c>dgm:dataModel</c> part.</param>
/// <param name="Name">Drawing name (<c>wp:docPr/@name</c>).</param>
/// <param name="WidthEmu">Display width in EMUs.</param>
/// <param name="HeightEmu">Display height in EMUs.</param>
/// <param name="Diagram">Complete parsed <see cref="SmartArtReadDiagram"/> payload.</param>
public sealed record WordReadSmartArtDiagram(
    string DataPartPath,
    string Name,
    long WidthEmu,
    long HeightEmu,
    SmartArtReadDiagram Diagram);

/// <summary>
/// Represents a parsed Word DrawingML chart (<c>word/charts/chartN.xml</c>) read via <see cref="OoxmlChartReader"/>.
/// </summary>
/// <param name="RelationshipId">Relationship ID linking the chart from <c>word/document.xml</c>.</param>
/// <param name="PartPath">Normalized OPC path to the chart part.</param>
/// <param name="Name">Drawing name (<c>wp:docPr/@name</c>).</param>
/// <param name="WidthEmu">Display width in EMUs.</param>
/// <param name="HeightEmu">Display height in EMUs.</param>
/// <param name="Chart">Complete parsed <see cref="OoxmlChartReadData"/> model.</param>
/// <param name="EmbeddedWorkbookPartPath">Resolved OPC path to the embedded <c>.xlsx</c> workbook, if linked.</param>
/// <param name="HasStylePart">Whether a companion <c>ChartStylePart</c> is linked from this chart.</param>
/// <param name="HasColorStylePart">Whether a companion <c>ChartColorStylePart</c> is linked from this chart.</param>
/// <param name="UserShapes">Parsed <c>ChartDrawingPart</c> user shapes attached to this chart.</param>
public sealed record WordReadChart(
    string RelationshipId,
    string PartPath,
    string Name,
    long WidthEmu,
    long HeightEmu,
    OoxmlChartReadData Chart,
    string? EmbeddedWorkbookPartPath,
    bool HasStylePart,
    bool HasColorStylePart,
    IReadOnlyList<ChartUserShapeModel> UserShapes);

/// <summary>
/// Represents a parsed Office 2016+ Word Extended Chart (<c>word/charts/chartExN.xml</c>, <c>cx:chartSpace</c>).
/// </summary>
/// <param name="RelationshipId">Relationship ID linking the extended chart from <c>word/document.xml</c>.</param>
/// <param name="PartPath">Normalized OPC path to the extended chart part.</param>
/// <param name="Name">Drawing name (<c>wp:docPr/@name</c>).</param>
/// <param name="WidthEmu">Display width in EMUs.</param>
/// <param name="HeightEmu">Display height in EMUs.</param>
/// <param name="Chart">Complete parsed <see cref="ExtendedChartReadData"/> model.</param>
public sealed record WordReadExtendedChart(
    string RelationshipId,
    string PartPath,
    string Name,
    long WidthEmu,
    long HeightEmu,
    ExtendedChartReadData Chart);

/// <summary>
/// Represents parsed write-reservation protection (<c>w:settings/w:writeProtection</c>).
/// </summary>
/// <param name="Recommended">Whether read-only opening is recommended (<c>w:recommended</c>).</param>
/// <param name="AlgorithmName">Agile hash algorithm name (<c>w:algorithmName</c>), if present.</param>
/// <param name="HashValue">Base64 password hash (<c>w:hashValue</c>), if present.</param>
/// <param name="SaltValue">Base64 cryptographic salt (<c>w:saltValue</c>), if present.</param>
/// <param name="SpinCount">Hash iteration spin count (<c>w:spinCount</c>), if present.</param>
public sealed record WordReadWriteProtection(
    bool Recommended,
    string? AlgorithmName,
    string? HashValue,
    string? SaltValue,
    int? SpinCount);

/// <summary>
/// Represents parsed editing protection (<c>w:settings/w:documentProtection</c>).
/// </summary>
/// <param name="EditMode">Editing restriction mode (<c>w:edit</c>), if present.</param>
/// <param name="Enforced">Whether enforcement is active (<c>w:enforcement</c>).</param>
/// <param name="FormattingOnly">Whether formatting restrictions are enabled (<c>w:formatting</c>).</param>
/// <param name="AlgorithmName">Agile hash algorithm name (<c>w:algorithmName</c>), if present.</param>
/// <param name="HashValue">Base64 password hash (<c>w:hashValue</c>), if present.</param>
/// <param name="SaltValue">Base64 cryptographic salt (<c>w:saltValue</c>), if present.</param>
/// <param name="SpinCount">Hash iteration spin count (<c>w:spinCount</c>), if present.</param>
public sealed record WordReadDocumentProtection(
    string? EditMode,
    bool Enforced,
    bool FormattingOnly,
    string? AlgorithmName,
    string? HashValue,
    string? SaltValue,
    int? SpinCount);

/// <summary>
/// Represents comprehensive document settings parsed from <c>word/settings.xml</c>.
/// </summary>
public sealed class WordReadDocumentSettings
{
    /// <summary>Initializes a new instance of <see cref="WordReadDocumentSettings"/>.</summary>
    public WordReadDocumentSettings(
        WordReadWriteProtection? writeProtection,
        WordReadDocumentProtection? documentProtection,
        string? view,
        int? zoomPercent,
        string? zoomPreset,
        bool trackRevisions,
        double? defaultTabStopPt,
        double? hyphenationZonePt,
        string? characterSpacingControl,
        bool bookFoldPrinting,
        bool mirrorMargins,
        bool? updateFields,
        bool evenAndOddHeaders,
        bool displayBackgroundShape,
        bool embedTrueTypeFonts,
        bool saveSubsetFonts,
        string? decimalSymbol,
        string? listSeparator,
        string? spellingProofState,
        string? grammarProofState,
        IReadOnlyList<WordCompatibilitySetting> compatibilitySettings,
        IReadOnlyDictionary<string, string> documentVariables)
    {
        WriteProtection = writeProtection;
        DocumentProtection = documentProtection;
        View = view;
        ZoomPercent = zoomPercent;
        ZoomPreset = zoomPreset;
        TrackRevisions = trackRevisions;
        DefaultTabStopPt = defaultTabStopPt;
        HyphenationZonePt = hyphenationZonePt;
        CharacterSpacingControl = characterSpacingControl;
        BookFoldPrinting = bookFoldPrinting;
        MirrorMargins = mirrorMargins;
        UpdateFields = updateFields;
        EvenAndOddHeaders = evenAndOddHeaders;
        DisplayBackgroundShape = displayBackgroundShape;
        EmbedTrueTypeFonts = embedTrueTypeFonts;
        SaveSubsetFonts = saveSubsetFonts;
        DecimalSymbol = decimalSymbol;
        ListSeparator = listSeparator;
        SpellingProofState = spellingProofState;
        GrammarProofState = grammarProofState;
        CompatibilitySettings = compatibilitySettings;
        DocumentVariables = documentVariables;
    }

    /// <summary>Gets write-reservation protection (<c>w:writeProtection</c>), if present.</summary>
    public WordReadWriteProtection? WriteProtection { get; }

    /// <summary>Gets document editing protection (<c>w:documentProtection</c>), if present.</summary>
    public WordReadDocumentProtection? DocumentProtection { get; }

    /// <summary>Gets the view mode (<c>w:view/@w:val</c>), if present.</summary>
    public string? View { get; }

    /// <summary>Gets the zoom magnification percentage (<c>w:zoom/@w:percent</c>), if present.</summary>
    public int? ZoomPercent { get; }

    /// <summary>Gets the zoom preset (<c>w:zoom/@w:val</c>), if present.</summary>
    public string? ZoomPreset { get; }

    /// <summary>Gets whether change tracking (<c>w:trackRevisions</c>) is enabled.</summary>
    public bool TrackRevisions { get; }

    /// <summary>Gets the default tab stop interval in points (<c>w:defaultTabStop/@w:val / 20.0</c>), if present.</summary>
    public double? DefaultTabStopPt { get; }

    /// <summary>Gets the hyphenation zone in points (<c>w:hyphenationZone/@w:val / 20.0</c>), if present.</summary>
    public double? HyphenationZonePt { get; }

    /// <summary>Gets the character spacing control mode (<c>w:characterSpacingControl/@w:val</c>), if present.</summary>
    public string? CharacterSpacingControl { get; }

    /// <summary>Gets whether <c>w:bookFoldPrinting</c> is enabled.</summary>
    public bool BookFoldPrinting { get; }

    /// <summary>Gets whether <c>w:mirrorMargins</c> is enabled.</summary>
    public bool MirrorMargins { get; }

    /// <summary>Gets the <c>w:updateFields</c> flag, if present.</summary>
    public bool? UpdateFields { get; }

    /// <summary>Gets whether <c>w:evenAndOddHeaders</c> is enabled.</summary>
    public bool EvenAndOddHeaders { get; }

    /// <summary>Gets whether <c>w:displayBackgroundShape</c> is enabled.</summary>
    public bool DisplayBackgroundShape { get; }

    /// <summary>Gets whether <c>w:embedTrueTypeFonts</c> is enabled.</summary>
    public bool EmbedTrueTypeFonts { get; }

    /// <summary>Gets whether <c>w:saveSubsetFonts</c> is enabled.</summary>
    public bool SaveSubsetFonts { get; }

    /// <summary>Gets the decimal symbol (<c>w:decimalSymbol/@w:val</c>), if present.</summary>
    public string? DecimalSymbol { get; }

    /// <summary>Gets the list separator (<c>w:listSeparator/@w:val</c>), if present.</summary>
    public string? ListSeparator { get; }

    /// <summary>Gets the spelling proof state (<c>w:proofState/@w:spelling</c>), if present.</summary>
    public string? SpellingProofState { get; }

    /// <summary>Gets the grammar proof state (<c>w:proofState/@w:grammar</c>), if present.</summary>
    public string? GrammarProofState { get; }

    /// <summary>Gets compatibility settings parsed from <c>w:compat/w:compatSetting</c>.</summary>
    public IReadOnlyList<WordCompatibilitySetting> CompatibilitySettings { get; }

    /// <summary>Gets document variables parsed from <c>w:docVars/w:docVar</c>.</summary>
    public IReadOnlyDictionary<string, string> DocumentVariables { get; }
}

/// <summary>
/// Represents a decoded OMML equation (<c>m:oMathPara</c> or <c>m:oMath</c>) extracted from a Word document.
/// </summary>
/// <param name="Latex">Canonical LaTeX source decoded via <c>OmmlXmlCodec</c> and <c>MathAstSerializer.ToLatex</c>.</param>
/// <param name="LinearText">Readable Unicode linear math text.</param>
/// <param name="IsDisplayMode"><see langword="true"/> for block <c>m:oMathPara</c>; <see langword="false"/> for inline <c>m:oMath</c>.</param>
public sealed record WordReadEquation(
    string Latex,
    string LinearText,
    bool IsDisplayMode);

/// <summary>
/// Represents parsed section line numbering settings (<c>w:sectPr/w:lnNumType</c>).
/// </summary>
/// <param name="CountBy">Line number increment (<c>w:countBy</c>).</param>
/// <param name="Start">Starting line number (<c>w:start</c>).</param>
/// <param name="DistanceTwips">Distance from text in twips (<c>w:distance</c>), if present.</param>
/// <param name="Restart">Restart mode (<c>w:restart</c>), if present.</param>
public sealed record WordReadLineNumbering(
    int? CountBy,
    int? Start,
    int? DistanceTwips,
    string? Restart);

/// <summary>
/// Represents an editable range permission marker (<c>w:permStart</c>) parsed from the document body.
/// </summary>
/// <param name="Id">Permission range identifier (<c>w:id</c>).</param>
/// <param name="EditorGroup">Authorized group (<c>w:edGrp</c>), if specified.</param>
/// <param name="Editor">Authorized individual editor (<c>w:ed</c>), if specified.</param>
public sealed record WordReadEditableRange(
    string Id,
    string? EditorGroup,
    string? Editor);

internal sealed class WordReadCompanionBundle
{
    public IReadOnlyList<WordReadGlossaryEntry> GlossaryEntries { get; init; } = Array.Empty<WordReadGlossaryEntry>();
    public IReadOnlyList<WordReadDocumentTask> Tasks { get; init; } = Array.Empty<WordReadDocumentTask>();
    public WordReadWebSettings? WebSettings { get; init; }
    public bool HasStylesWithEffects { get; init; }
    public IReadOnlyList<WordReadPrinterSettings> PrinterSettingsParts { get; init; } = Array.Empty<WordReadPrinterSettings>();
    public IReadOnlyList<WordReadMailMergeRecipient> MailMergeRecipients { get; init; } = Array.Empty<WordReadMailMergeRecipient>();
    public IReadOnlyList<WordReadEmbeddedFont> EmbeddedFonts { get; init; } = Array.Empty<WordReadEmbeddedFont>();
    public IReadOnlyList<WordReadSmartTag> SmartTags { get; init; } = Array.Empty<WordReadSmartTag>();
    public WordReadCoverPageProperties? CoverPageProperties { get; init; }
    public IReadOnlyList<WordReadSmartArtDiagram> SmartArtDiagrams { get; init; } = Array.Empty<WordReadSmartArtDiagram>();
    public IReadOnlyList<WordReadChart> Charts { get; init; } = Array.Empty<WordReadChart>();
    public IReadOnlyList<WordReadExtendedChart> ExtendedCharts { get; init; } = Array.Empty<WordReadExtendedChart>();
    public byte[]? ThumbnailBytes { get; init; }
    public IReadOnlyDictionary<string, string> DocumentVariables { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);
    public WordReadDocumentSettings? DocumentSettings { get; init; }
    public IReadOnlyList<WordReadEquation> Equations { get; init; } = Array.Empty<WordReadEquation>();
    public string? BackgroundColorHex { get; init; }
    public IReadOnlyList<WordReadEditableRange> EditableRanges { get; init; } = Array.Empty<WordReadEditableRange>();
}

public sealed partial class WordReadDocument
{
    private static readonly IReadOnlyDictionary<string, string> EmptyStringMap =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Gets Building Block / AutoText entries parsed from <c>word/glossary/document.xml</c>.</summary>
    public IReadOnlyList<WordReadGlossaryEntry> GlossaryEntries =>
        _companionParts?.GlossaryEntries ?? Array.Empty<WordReadGlossaryEntry>();

    /// <summary>Gets offline Office 2021+ tasks parsed from <c>word/tasks.xml</c>.</summary>
    public IReadOnlyList<WordReadDocumentTask> Tasks =>
        _companionParts?.Tasks ?? Array.Empty<WordReadDocumentTask>();

    /// <summary>Gets web layout settings parsed from <c>word/webSettings.xml</c>, if present.</summary>
    public WordReadWebSettings? WebSettings => _companionParts?.WebSettings;

    /// <summary>Gets whether the package contains a <c>word/stylesWithEffects.xml</c> (<c>StylesWithEffectsPart</c>).</summary>
    public bool HasStylesWithEffects => _companionParts?.HasStylesWithEffects == true;

    /// <summary>Gets binary printer settings parts (<c>word/printerSettings/printerSettingsN.bin</c>).</summary>
    public IReadOnlyList<WordReadPrinterSettings> PrinterSettingsParts =>
        _companionParts?.PrinterSettingsParts ?? Array.Empty<WordReadPrinterSettings>();

    /// <summary>Gets Mail Merge recipient records parsed from <c>word/recipientData.xml</c>.</summary>
    public IReadOnlyList<WordReadMailMergeRecipient> MailMergeRecipients =>
        _companionParts?.MailMergeRecipients ?? Array.Empty<WordReadMailMergeRecipient>();

    /// <summary>Gets embedded fonts read from <c>word/fontTable.xml</c> + <c>word/fonts/fontN.odttf</c>, automatically de-obfuscated.</summary>
    public IReadOnlyList<WordReadEmbeddedFont> EmbeddedFonts =>
        _companionParts?.EmbeddedFonts ?? Array.Empty<WordReadEmbeddedFont>();

    /// <summary>Gets inline Word Smart Tags (<c>w:smartTag</c>) found in the document body.</summary>
    public IReadOnlyList<WordReadSmartTag> SmartTags =>
        _companionParts?.SmartTags ?? Array.Empty<WordReadSmartTag>();

    /// <summary>Gets Cover Page Properties parsed from Custom XML (<c>http://schemas.microsoft.com/office/2006/coverPageProps</c>), if present.</summary>
    public WordReadCoverPageProperties? CoverPageProperties => _companionParts?.CoverPageProperties;

    /// <summary>Gets parsed SmartArt diagrams (<c>word/diagrams/*</c>) embedded in the document body.</summary>
    public IReadOnlyList<WordReadSmartArtDiagram> SmartArtDiagrams =>
        _companionParts?.SmartArtDiagrams ?? Array.Empty<WordReadSmartArtDiagram>();

    /// <summary>Gets parsed DrawingML charts (<c>word/charts/chartN.xml</c>) embedded in the document body.</summary>
    public IReadOnlyList<WordReadChart> Charts =>
        _companionParts?.Charts ?? Array.Empty<WordReadChart>();

    /// <summary>Gets parsed Office 2016+ Extended Charts (<c>word/charts/chartExN.xml</c>) embedded in the document body.</summary>
    public IReadOnlyList<WordReadExtendedChart> ExtendedCharts =>
        _companionParts?.ExtendedCharts ?? Array.Empty<WordReadExtendedChart>();

    /// <summary>Gets raw OPC thumbnail image bytes (<c>docProps/thumbnail.*</c>), if present.</summary>
    public byte[]? ThumbnailBytes => _companionParts?.ThumbnailBytes;

    /// <summary>Gets Word document variables parsed from <c>word/settings.xml</c> (<c>w:docVars/w:docVar</c>).</summary>
    public IReadOnlyDictionary<string, string> DocumentVariables =>
        _companionParts?.DocumentVariables ?? EmptyStringMap;

    /// <summary>Gets comprehensive document settings parsed from <c>word/settings.xml</c>, if present.</summary>
    public WordReadDocumentSettings? DocumentSettings => _companionParts?.DocumentSettings;

    /// <summary>Gets structured OMML equations (<c>m:oMathPara</c> / <c>m:oMath</c>) decoded to LaTeX and linear text.</summary>
    public IReadOnlyList<WordReadEquation> Equations =>
        _companionParts?.Equations ?? Array.Empty<WordReadEquation>();

    /// <summary>Gets the document solid background color hex (<c>w:background/@w:color</c>), if present.</summary>
    public string? BackgroundColorHex => _companionParts?.BackgroundColorHex;

    /// <summary>Gets editable range permission start markers (<c>w:permStart</c>) found in the document body.</summary>
    public IReadOnlyList<WordReadEditableRange> EditableRanges =>
        _companionParts?.EditableRanges ?? Array.Empty<WordReadEditableRange>();
}
