using System;
using System.Collections.Generic;
using Morion.Document.Styling;

namespace Morion.Document.Pdf;

/// <summary>Interactive PDF AcroForm field categories.</summary>
public enum PdfFormFieldKind
{
    /// <summary>Represents the text member.</summary>
    Text = 0,
    /// <summary>Represents the multiline text member.</summary>
    MultilineText = 1,
    /// <summary>Represents the checkbox member.</summary>
    Checkbox = 2,
    /// <summary>Represents the radio group member.</summary>
    RadioGroup = 3,
    /// <summary>Represents the combo box member.</summary>
    ComboBox = 4,
    /// <summary>Represents the list box member.</summary>
    ListBox = 5,
    /// <summary>Represents the push button member.</summary>
    PushButton = 6,
    /// <summary>Represents the signature member.</summary>
    Signature = 7
}

/// <summary>An option entry for a ComboBox, ListBox, or RadioGroup field.</summary>
public sealed record PdfFormOption(string Value, string DisplayLabel)
{
    /// <summary>Performs the create operation.</summary>
    public static PdfFormOption Create(string value, string? displayLabel = null) =>
        new(value ?? string.Empty, string.IsNullOrEmpty(displayLabel) ? (value ?? string.Empty) : displayLabel);
}

/// <summary>A single radio button option within a RadioGroup, including its PDF widget rectangle.</summary>
public sealed record PdfRadioOption(string Value, string DisplayLabel, PdfRect Rect, int PageIndex = 0);

/// <summary>
/// Full descriptor of an interactive PDF AcroForm field, used by both the AcroForm writer
/// and the AcroForm parser / filler.
/// </summary>
public sealed record PdfFormFieldDefinition
{
    private readonly string _fullName = string.Empty;

    /// <summary>Gets or sets the name.</summary>
    public required string Name { get; init; }

    /// <summary>Gets or configures full name.</summary>
    public string FullName
    {
        get => string.IsNullOrEmpty(_fullName) ? Name : _fullName;
        init => _fullName = value ?? string.Empty;
    }

    /// <summary>Gets or sets the kind.</summary>
    public PdfFormFieldKind Kind { get; init; } = PdfFormFieldKind.Text;
    /// <summary>Gets or sets the page index.</summary>
    public int PageIndex { get; init; }
    /// <summary>Gets or sets the rect.</summary>
    public PdfRect Rect { get; init; }
    /// <summary>Gets or sets the value.</summary>
    public string? Value { get; init; }
    /// <summary>Gets or sets the default value.</summary>
    public string? DefaultValue { get; init; }
    /// <summary>Gets or sets the options.</summary>
    public IReadOnlyList<PdfFormOption> Options { get; init; } = [];
    /// <summary>Gets or sets the radio options.</summary>
    public IReadOnlyList<PdfRadioOption> RadioOptions { get; init; } = [];
    /// <summary>Gets or sets the is required.</summary>
    public bool IsRequired { get; init; }
    /// <summary>Gets or sets the is read only.</summary>
    public bool IsReadOnly { get; init; }
    /// <summary>Gets or sets the max length.</summary>
    public int? MaxLength { get; init; }
    /// <summary>Gets or sets the font size pt.</summary>
    public double FontSizePt { get; init; } = 10.5;
    /// <summary>Gets or sets the tooltip.</summary>
    public string? Tooltip { get; init; }
    /// <summary>Gets or sets the on state name.</summary>
    public string OnStateName { get; init; } = "Yes";
    /// <summary>Gets or sets the text color hex.</summary>
    public string TextColorHex { get; init; } = DocumentFluentPalette.TextPrimary;
    /// <summary>Gets or sets the background hex.</summary>
    public string BackgroundHex { get; init; } = "FFFFFF";
    /// <summary>Gets or sets the border hex.</summary>
    public string BorderHex { get; init; } = "8A8886";

    internal int FieldObjectNumber { get; init; }
    internal IReadOnlyList<int> WidgetObjectNumbers { get; init; } = [];
    internal IReadOnlyList<(int WidgetObjectNumber, PdfRect Rect, int PageIndex)> WidgetRefs { get; init; } = [];
    internal IReadOnlyList<(string Value, int WidgetObjectNumber, PdfRect Rect, int PageIndex)> RadioWidgetRefs { get; init; } = [];
}

/// <summary>Options controlling interactive PDF AcroForm filling and optional flattening.</summary>
public sealed class PdfFormFillOptions
{
    /// <summary>Initializes a new instance of <see cref="PdfFormFillOptions"/>.</summary>
    public PdfFormFillOptions() { }

    /// <summary>Initializes a new instance of <see cref="PdfFormFillOptions"/>.</summary>
    public PdfFormFillOptions(
        bool flatten = false,
        string? password = null,
        PdfVersion? targetVersion = null,
        byte[]? embeddedFontBytes = null,
        bool autoDiscoverSystemFont = true)
    {
        Flatten = flatten;
        Password = password;
        TargetVersion = targetVersion;
        EmbeddedFontBytes = embeddedFontBytes;
        AutoDiscoverSystemFont = autoDiscoverSystemFont;
    }

    /// <summary>When true, bakes field appearances into static page content and removes interactive form widgets.</summary>
    public bool Flatten { get; set; }

    /// <summary>Optional user or owner password for opening encrypted source PDFs.</summary>
    public string? Password { get; set; }

    /// <summary>Optional target PDF specification version (applies when flattening or rewriting).</summary>
    public PdfVersion? TargetVersion { get; set; }

    /// <summary>Optional TrueType (.ttf/.ttc) bytes for embedded subset CJK/Unicode appearance rendering.</summary>
    public byte[]? EmbeddedFontBytes { get; set; }

    /// <summary>When true and no explicit font bytes are provided, attempts to auto-discover a system CJK TrueType font.</summary>
    public bool AutoDiscoverSystemFont { get; set; } = true;
}

/// <summary>Top-down positioned option specification for a RadioGroup widget on a fixed-layout PDF page.</summary>
public sealed record PdfRadioOptionPlacement(string Value, string DisplayLabel, double XPt, double YPt, double SizePt = 14.0);

/// <summary>Fluent configurator for an interactive AcroForm field added via <see cref="PdfPageBuilder"/> or <see cref="PdfDocumentBuilder"/>.</summary>
public sealed class PdfFormFieldBuilder
{
    internal string? ValueText { get; private set; }
    internal string? DefaultValueText { get; private set; }
    internal bool IsRequiredFlag { get; private set; }
    internal bool IsReadOnlyFlag { get; private set; }
    internal int? MaxLengthValue { get; private set; }
    internal double FontSizePtValue { get; private set; } = 10.5;
    internal string? TooltipText { get; private set; }
    internal string OnStateNameValue { get; private set; } = "Yes";
    internal string TextColorHexValue { get; private set; } = DocumentFluentPalette.TextPrimary;
    internal string BackgroundHexValue { get; private set; } = "FFFFFF";
    internal string BorderHexValue { get; private set; } = "8A8886";
    internal string? LabelText { get; private set; }
    internal double? FieldWidthPtOverride { get; private set; }
    internal double? FieldHeightPtOverride { get; private set; }
    internal double LabelWidthPtValue { get; private set; } = 130.0;

    /// <summary>Performs the value operation.</summary>
    public PdfFormFieldBuilder Value(string? value) { ValueText = value; return this; }
    /// <summary>Performs the default value operation.</summary>
    public PdfFormFieldBuilder DefaultValue(string? value) { DefaultValueText = value; return this; }
    /// <summary>Performs the required operation.</summary>
    public PdfFormFieldBuilder Required(bool required = true) { IsRequiredFlag = required; return this; }
    /// <summary>Performs the read only operation.</summary>
    public PdfFormFieldBuilder ReadOnly(bool readOnly = true) { IsReadOnlyFlag = readOnly; return this; }
    /// <summary>Performs the max length operation.</summary>
    public PdfFormFieldBuilder MaxLength(int maxLength) { ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLength); MaxLengthValue = maxLength; return this; }
    /// <summary>Performs the font size operation.</summary>
    public PdfFormFieldBuilder FontSize(double pt) { ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pt); FontSizePtValue = pt; return this; }
    /// <summary>Performs the tooltip operation.</summary>
    public PdfFormFieldBuilder Tooltip(string? tooltip) { TooltipText = tooltip; return this; }
    /// <summary>Performs the on state operation.</summary>
    public PdfFormFieldBuilder OnState(string stateName) { ArgumentException.ThrowIfNullOrWhiteSpace(stateName); OnStateNameValue = stateName; return this; }
    /// <summary>Performs the text color operation.</summary>
    public PdfFormFieldBuilder TextColor(string hex) { TextColorHexValue = DocumentColor.NormalizeHex(hex); return this; }
    /// <summary>Performs the background color operation.</summary>
    public PdfFormFieldBuilder BackgroundColor(string hex) { BackgroundHexValue = DocumentColor.NormalizeHex(hex); return this; }
    /// <summary>Performs the border color operation.</summary>
    public PdfFormFieldBuilder BorderColor(string hex) { BorderHexValue = DocumentColor.NormalizeHex(hex); return this; }
    /// <summary>Performs the label operation.</summary>
    public PdfFormFieldBuilder Label(string? label) { LabelText = label; return this; }
    /// <summary>Performs the field width operation.</summary>
    public PdfFormFieldBuilder FieldWidth(double widthPt) { ArgumentOutOfRangeException.ThrowIfNegativeOrZero(widthPt); FieldWidthPtOverride = widthPt; return this; }
    /// <summary>Performs the field height operation.</summary>
    public PdfFormFieldBuilder FieldHeight(double heightPt) { ArgumentOutOfRangeException.ThrowIfNegativeOrZero(heightPt); FieldHeightPtOverride = heightPt; return this; }
    /// <summary>Performs the label width operation.</summary>
    public PdfFormFieldBuilder LabelWidth(double widthPt) { ArgumentOutOfRangeException.ThrowIfNegative(widthPt); LabelWidthPtValue = widthPt; return this; }

    internal PdfFormFieldDefinition Build(
        string name,
        PdfFormFieldKind kind,
        PdfRect rect,
        int pageIndex,
        IReadOnlyList<PdfFormOption>? options = null,
        IReadOnlyList<PdfRadioOption>? radioOptions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new PdfFormFieldDefinition
        {
            Name = name,
            FullName = name,
            Kind = kind,
            PageIndex = pageIndex,
            Rect = rect,
            Value = ValueText,
            DefaultValue = DefaultValueText ?? ValueText,
            Options = options ?? [],
            RadioOptions = radioOptions ?? [],
            IsRequired = IsRequiredFlag,
            IsReadOnly = IsReadOnlyFlag,
            MaxLength = MaxLengthValue,
            FontSizePt = FontSizePtValue,
            Tooltip = TooltipText,
            OnStateName = OnStateNameValue,
            TextColorHex = TextColorHexValue,
            BackgroundHex = BackgroundHexValue,
            BorderHex = BorderHexValue
        };
    }
}

internal sealed record PdfPositionedFormFieldItem(
    double XPt,
    double YPt,
    double WidthPt,
    double HeightPt,
    PdfFormFieldDefinition Field,
    IReadOnlyList<PdfRadioOptionPlacement>? RadioPlacements = null);

internal sealed record PdfFormFieldBlock(
    string? Label,
    double FieldWidthPt,
    double FieldHeightPt,
    double LabelWidthPt,
    PdfFormFieldDefinition Field) : PdfBlock;

internal static class PdfFormFieldFactory
{
    public static List<PdfFormOption> ToOptions(IEnumerable<string> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var list = new List<PdfFormOption>();
        foreach (string item in items) list.Add(PdfFormOption.Create(item));
        return list;
    }

    public static List<PdfFormOption> CopyOptions(IEnumerable<PdfFormOption> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return [.. items];
    }

    public static PdfFormFieldBlock CreateFlow(
        string name,
        PdfFormFieldKind kind,
        string? label,
        string? initialValue,
        double defaultWidthPt,
        double defaultHeightPt,
        IReadOnlyList<PdfFormOption>? options,
        Action<PdfFormFieldBuilder>? configure)
    {
        var b = new PdfFormFieldBuilder();
        if (initialValue is not null) b.Value(initialValue);
        if (label is not null) b.Label(label);
        configure?.Invoke(b);
        double w = b.FieldWidthPtOverride ?? defaultWidthPt;
        double h = b.FieldHeightPtOverride ?? defaultHeightPt;
        PdfFormFieldDefinition def = b.Build(name, kind, new PdfRect(0, 0, w, h), 0, options);
        return new PdfFormFieldBlock(b.LabelText, w, h, b.LabelWidthPtValue, def);
    }

    public static PdfPositionedFormFieldItem CreatePositioned(
        string name,
        PdfFormFieldKind kind,
        double xPt,
        double yPt,
        double widthPt,
        double heightPt,
        string? initialValue,
        IReadOnlyList<PdfFormOption>? options,
        IReadOnlyList<PdfRadioOptionPlacement>? radioPlacements,
        Action<PdfFormFieldBuilder>? configure)
    {
        var b = new PdfFormFieldBuilder();
        if (initialValue is not null) b.Value(initialValue);
        configure?.Invoke(b);
        PdfFormFieldDefinition def = b.Build(name, kind, new PdfRect(0, 0, widthPt, heightPt), 0, options);
        return new PdfPositionedFormFieldItem(xPt, yPt, widthPt, heightPt, def, radioPlacements);
    }
}
