using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Morion.Document.Media;

namespace Morion.Document.Templates;

/// <summary>
/// Discriminator identifying the strongly-typed payload stored inside a <see cref="TemplateDataValue"/>.
/// </summary>
public enum TemplateValueKind
{
    /// <summary>Represents a missing or explicit null value (always falsy).</summary>
    Null = 0,

    /// <summary>Represents a UTF-16 string value.</summary>
    String = 1,

    /// <summary>Represents a numeric value with an invariant formatted representation.</summary>
    Number = 2,

    /// <summary>Represents a boolean flag value.</summary>
    Boolean = 3,

    /// <summary>Represents an inline image payload (<c>{{image:Key}}</c>).</summary>
    Image = 4,

    /// <summary>Represents a nested key-value object map (<see cref="TemplateDataModel"/>).</summary>
    Object = 5,

    /// <summary>Represents an ordered sequence of values for loop expansion (<c>{{#List}}...{{/List}}</c>).</summary>
    List = 6
}

/// <summary>
/// Strongly-typed image payload used to satisfy <c>{{image:Key}}</c> template placeholders without reflection.
/// </summary>
public sealed class TemplateImageValue
{
    /// <summary>
    /// Initializes a new <see cref="TemplateImageValue"/> with raw image bytes, optional display dimensions, and optional effects.
    /// </summary>
    /// <param name="bytes">Raw encoded image bytes (PNG, JPEG, GIF, BMP, WebP, or SVG).</param>
    /// <param name="widthInches">Optional explicit target width in inches.</param>
    /// <param name="heightInches">Optional explicit target height in inches.</param>
    /// <param name="altText">Optional accessibility description embedded on the image element.</param>
    /// <param name="effects">Optional blending, masking, rough-edge, or DrawingML visual effects.</param>
    public TemplateImageValue(
        byte[] bytes,
        double? widthInches = null,
        double? heightInches = null,
        string? altText = null,
        DocumentImageEffectOptions? effects = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length == 0)
        {
            throw new ArgumentException("Template image payload cannot be empty.", nameof(bytes));
        }

        if (widthInches.HasValue)
        {
            if (!double.IsFinite(widthInches.Value) || widthInches.Value <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(widthInches), widthInches.Value, "Image width must be finite and positive.");
            }
        }

        if (heightInches.HasValue)
        {
            if (!double.IsFinite(heightInches.Value) || heightInches.Value <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(heightInches), heightInches.Value, "Image height must be finite and positive.");
            }
        }

        Bytes = bytes;
        WidthInches = widthInches;
        HeightInches = heightInches;
        AltText = string.IsNullOrWhiteSpace(altText) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(altText.Trim());
        Effects = effects;
    }

    /// <summary>Gets the raw encoded image bytes.</summary>
    public byte[] Bytes { get; }

    /// <summary>Gets the optional explicit target width in inches.</summary>
    public double? WidthInches { get; }

    /// <summary>Gets the optional explicit target height in inches.</summary>
    public double? HeightInches { get; }

    /// <summary>Gets the optional alt-text description for accessibility.</summary>
    public string? AltText { get; }

    /// <summary>Gets the optional image blending and visual effects configuration.</summary>
    public DocumentImageEffectOptions? Effects { get; }
}

/// <summary>
/// NativeAOT-safe immutable discriminated value stored inside a <see cref="TemplateDataModel"/>.
/// Avoids boxing and reflection across scalar, boolean, image, nested object, and list bindings.
/// </summary>
public sealed class TemplateDataValue
{
    /// <summary>Gets a shared singleton representing an empty/null template value.</summary>
    public static TemplateDataValue Null { get; } = new(TemplateValueKind.Null);

    /// <summary>Gets a shared singleton representing boolean <see langword="true"/>.</summary>
    public static TemplateDataValue True { get; } = new(TemplateValueKind.Boolean, booleanValue: true, stringValue: "true");

    /// <summary>Gets a shared singleton representing boolean <see langword="false"/>.</summary>
    public static TemplateDataValue False { get; } = new(TemplateValueKind.Boolean, booleanValue: false, stringValue: "false");

    private TemplateDataValue(
        TemplateValueKind kind,
        string? stringValue = null,
        double numberValue = 0.0,
        bool booleanValue = false,
        TemplateImageValue? imageValue = null,
        TemplateDataModel? objectValue = null,
        IReadOnlyList<TemplateDataValue>? listValue = null)
    {
        Kind = kind;
        StringValue = stringValue;
        NumberValue = numberValue;
        BooleanValue = booleanValue;
        ImageValue = imageValue;
        ObjectValue = objectValue;
        ListValue = listValue;
    }

    /// <summary>Gets the value category discriminator.</summary>
    public TemplateValueKind Kind { get; }

    /// <summary>Gets the underlying string or formatted scalar representation when applicable.</summary>
    public string? StringValue { get; }

    /// <summary>Gets the numeric value when <see cref="Kind"/> is <see cref="TemplateValueKind.Number"/>.</summary>
    public double NumberValue { get; }

    /// <summary>Gets the boolean value when <see cref="Kind"/> is <see cref="TemplateValueKind.Boolean"/>.</summary>
    public bool BooleanValue { get; }

    /// <summary>Gets the image payload when <see cref="Kind"/> is <see cref="TemplateValueKind.Image"/>.</summary>
    public TemplateImageValue? ImageValue { get; }

    /// <summary>Gets the nested object map when <see cref="Kind"/> is <see cref="TemplateValueKind.Object"/>.</summary>
    public TemplateDataModel? ObjectValue { get; }

    /// <summary>Gets the item sequence when <see cref="Kind"/> is <see cref="TemplateValueKind.List"/>.</summary>
    public IReadOnlyList<TemplateDataValue>? ListValue { get; }

    /// <summary>
    /// Gets a value indicating whether this value evaluates as truthy in Mustache <c>{{#Key}}</c> sections.
    /// </summary>
    public bool IsTruthy => Kind switch
    {
        TemplateValueKind.Null => false,
        TemplateValueKind.Boolean => BooleanValue,
        TemplateValueKind.String => !string.IsNullOrEmpty(StringValue),
        TemplateValueKind.Number => NumberValue != 0.0 && !double.IsNaN(NumberValue),
        TemplateValueKind.Image => ImageValue is { Bytes.Length: > 0 },
        TemplateValueKind.Object => ObjectValue is { Count: > 0 },
        TemplateValueKind.List => ListValue is { Count: > 0 },
        _ => false
    };

    /// <summary>Creates a string (or null) template value.</summary>
    /// <param name="value">The string text, or <see langword="null"/> for <see cref="Null"/>.</param>
    public static TemplateDataValue FromString(string? value) =>
        value is null ? Null : new TemplateDataValue(TemplateValueKind.String, stringValue: value);

    /// <summary>Creates a numeric template value with an optional explicit formatted representation.</summary>
    /// <param name="value">Numeric value used for truthiness and display.</param>
    /// <param name="formattedText">Optional pre-formatted invariant text representation.</param>
    public static TemplateDataValue FromNumber(double value, string? formattedText = null) =>
        new(
            TemplateValueKind.Number,
            stringValue: formattedText ?? value.ToString("G15", CultureInfo.InvariantCulture),
            numberValue: value);

    /// <summary>Creates a boolean template value using cached singletons.</summary>
    /// <param name="value">Boolean flag value.</param>
    public static TemplateDataValue FromBoolean(bool value) => value ? True : False;

    /// <summary>Creates an image template value.</summary>
    /// <param name="bytes">Raw encoded image bytes.</param>
    /// <param name="widthInches">Optional explicit target width in inches.</param>
    /// <param name="heightInches">Optional explicit target height in inches.</param>
    /// <param name="altText">Optional accessibility description.</param>
    /// <param name="effects">Optional blending, masking, rough-edge, or DrawingML effects.</param>
    public static TemplateDataValue FromImage(
        byte[] bytes,
        double? widthInches = null,
        double? heightInches = null,
        string? altText = null,
        DocumentImageEffectOptions? effects = null) =>
        new(TemplateValueKind.Image, imageValue: new TemplateImageValue(bytes, widthInches, heightInches, altText, effects));

    /// <summary>Creates an image template value from an existing <see cref="TemplateImageValue"/>.</summary>
    /// <param name="image">Image payload instance.</param>
    public static TemplateDataValue FromImage(TemplateImageValue image)
    {
        ArgumentNullException.ThrowIfNull(image);
        return new TemplateDataValue(TemplateValueKind.Image, imageValue: image);
    }

    /// <summary>Creates a nested object template value.</summary>
    /// <param name="model">Child object data model.</param>
    public static TemplateDataValue FromObject(TemplateDataModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return new TemplateDataValue(TemplateValueKind.Object, objectValue: model);
    }

    /// <summary>Creates a list template value for loop binding.</summary>
    /// <param name="items">Ordered items in the sequence.</param>
    public static TemplateDataValue FromList(IReadOnlyList<TemplateDataValue> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return new TemplateDataValue(TemplateValueKind.List, listValue: items);
    }

    /// <summary>
    /// Converts scalar values to their invariant display string for <c>{{Key}}</c> substitution.
    /// Non-scalar payloads (<see cref="TemplateValueKind.Object"/>, <see cref="TemplateValueKind.List"/>,
    /// <see cref="TemplateValueKind.Image"/>, and <see cref="TemplateValueKind.Null"/>) return an empty string.
    /// </summary>
    public string ToDisplayString() => Kind switch
    {
        TemplateValueKind.String => StringValue ?? string.Empty,
        TemplateValueKind.Number => StringValue ?? NumberValue.ToString("G15", CultureInfo.InvariantCulture),
        TemplateValueKind.Boolean => BooleanValue ? "true" : "false",
        _ => string.Empty
    };
}

/// <summary>
/// Options controlling Mustache-style template data binding behavior across Word and PowerPoint editors.
/// </summary>
public sealed class TemplateBindOptions
{
    /// <summary>
    /// Gets or sets a value indicating whether unresolved scalar or image placeholders (e.g., <c>{{Missing}}</c>)
    /// are replaced with an empty string (<see langword="true"/>, default) or left untouched in output text (<see langword="false"/>).
    /// </summary>
    public bool RemoveUnmatchedTags { get; set; } = true;

    /// <summary>
    /// Gets or sets the fallback width in inches applied to <c>{{image:Key}}</c> placeholders when neither
    /// the placeholder tag nor <see cref="TemplateImageValue"/> specifies explicit dimensions.
    /// </summary>
    public double DefaultImageWidthInches { get; set; } = 2.0;
}

/// <summary>
/// Fluent builder for constructing strongly-typed list sequences inside a <see cref="TemplateDataModel"/>.
/// </summary>
public sealed class TemplateDataListBuilder
{
    private readonly List<TemplateDataValue> _items = [];

    /// <summary>Appends a new object item configured through a fluent callback.</summary>
    /// <param name="configure">Callback populating the item's fields.</param>
    public TemplateDataListBuilder AddItem(Action<TemplateDataModel> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var item = TemplateDataModel.Create();
        configure(item);
        _items.Add(TemplateDataValue.FromObject(item));
        return this;
    }

    /// <summary>Appends an existing <see cref="TemplateDataModel"/> as an object item.</summary>
    /// <param name="item">Pre-constructed item model.</param>
    public TemplateDataListBuilder AddItem(TemplateDataModel item)
    {
        ArgumentNullException.ThrowIfNull(item);
        _items.Add(TemplateDataValue.FromObject(item));
        return this;
    }

    /// <summary>Appends a scalar string item (accessible via <c>{{.}}</c> inside loop templates).</summary>
    /// <param name="value">String value to add.</param>
    public TemplateDataListBuilder AddScalar(string? value)
    {
        _items.Add(TemplateDataValue.FromString(value));
        return this;
    }

    /// <summary>Appends a scalar numeric item (accessible via <c>{{.}}</c> inside loop templates).</summary>
    /// <param name="value">Numeric value to add.</param>
    /// <param name="format">Optional standard numeric format string evaluated with <see cref="CultureInfo.InvariantCulture"/>.</param>
    public TemplateDataListBuilder AddScalar(double value, string? format = null)
    {
        string formatted = string.IsNullOrEmpty(format)
            ? value.ToString("G15", CultureInfo.InvariantCulture)
            : value.ToString(format, CultureInfo.InvariantCulture);
        _items.Add(TemplateDataValue.FromNumber(value, formatted));
        return this;
    }

    /// <summary>Appends a scalar boolean item.</summary>
    /// <param name="value">Boolean value to add.</param>
    public TemplateDataListBuilder AddScalar(bool value)
    {
        _items.Add(TemplateDataValue.FromBoolean(value));
        return this;
    }

    /// <summary>Appends multiple scalar string items in a single zero-allocation span call.</summary>
    /// <param name="values">Scalar strings to append.</param>
    public TemplateDataListBuilder AddStrings(params ReadOnlySpan<string> values)
    {
        foreach (string value in values)
        {
            _items.Add(TemplateDataValue.FromString(value));
        }

        return this;
    }

    /// <summary>Appends an image item to the list.</summary>
    /// <param name="bytes">Raw encoded image bytes.</param>
    /// <param name="widthInches">Optional explicit target width in inches.</param>
    /// <param name="heightInches">Optional explicit target height in inches.</param>
    /// <param name="altText">Optional accessibility description.</param>
    /// <param name="effects">Optional blending, masking, rough-edge, or DrawingML effects.</param>
    public TemplateDataListBuilder AddImage(
        byte[] bytes,
        double? widthInches = null,
        double? heightInches = null,
        string? altText = null,
        DocumentImageEffectOptions? effects = null)
    {
        _items.Add(TemplateDataValue.FromImage(bytes, widthInches, heightInches, altText, effects));
        return this;
    }

    /// <summary>Appends a raw <see cref="TemplateDataValue"/> directly.</summary>
    /// <param name="value">Template value to append.</param>
    public TemplateDataListBuilder AddValue(TemplateDataValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        _items.Add(value);
        return this;
    }

    internal IReadOnlyList<TemplateDataValue> Build() => _items.ToArray();
}

/// <summary>
/// NativeAOT-safe, zero-reflection hierarchical data model for declarative Mustache-style binding
/// (<c>{{Key}}</c>, <c>{{Nested.Key}}</c>, <c>{{#Items}}...{{/Items}}</c>, <c>{{^Empty}}...{{/Empty}}</c>,
/// and <c>{{image:Logo}}</c>) across Word and PowerPoint templates.
/// </summary>
public sealed class TemplateDataModel
{
    private readonly Dictionary<string, TemplateDataValue> _values = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Creates a new empty <see cref="TemplateDataModel"/>.</summary>
    public static TemplateDataModel Create() => new();

    /// <summary>Gets the number of top-level keys defined in this model.</summary>
    public int Count => _values.Count;

    /// <summary>Gets a read-only view of the top-level key-value entries.</summary>
    public IReadOnlyDictionary<string, TemplateDataValue> Values => _values;

    /// <summary>Sets a string scalar value for <paramref name="key"/>.</summary>
    /// <param name="key">Case-insensitive binding key.</param>
    /// <param name="value">Text value, or <see langword="null"/>.</param>
    public TemplateDataModel Set(string key, string? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _values[key.Trim()] = TemplateDataValue.FromString(value);
        return this;
    }

    /// <summary>Sets a 32-bit integer value for <paramref name="key"/>.</summary>
    /// <param name="key">Case-insensitive binding key.</param>
    /// <param name="value">Integer value.</param>
    public TemplateDataModel Set(string key, int value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _values[key.Trim()] = TemplateDataValue.FromNumber(value, value.ToString(CultureInfo.InvariantCulture));
        return this;
    }

    /// <summary>Sets a 64-bit integer value for <paramref name="key"/>.</summary>
    /// <param name="key">Case-insensitive binding key.</param>
    /// <param name="value">Long integer value.</param>
    public TemplateDataModel Set(string key, long value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _values[key.Trim()] = TemplateDataValue.FromNumber(value, value.ToString(CultureInfo.InvariantCulture));
        return this;
    }

    /// <summary>Sets a floating-point number value for <paramref name="key"/> with optional invariant format.</summary>
    /// <param name="key">Case-insensitive binding key.</param>
    /// <param name="value">Numeric value.</param>
    /// <param name="format">Optional standard numeric format string (e.g., <c>"N2"</c> or <c>"0.##"</c>).</param>
    public TemplateDataModel Set(string key, double value, string? format = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        string text = string.IsNullOrEmpty(format)
            ? value.ToString("G15", CultureInfo.InvariantCulture)
            : value.ToString(format, CultureInfo.InvariantCulture);
        _values[key.Trim()] = TemplateDataValue.FromNumber(value, text);
        return this;
    }

    /// <summary>Sets a decimal number value for <paramref name="key"/> with optional invariant format.</summary>
    /// <param name="key">Case-insensitive binding key.</param>
    /// <param name="value">Decimal value.</param>
    /// <param name="format">Optional standard numeric format string (e.g., <c>"N2"</c>).</param>
    public TemplateDataModel Set(string key, decimal value, string? format = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        string text = string.IsNullOrEmpty(format)
            ? value.ToString(CultureInfo.InvariantCulture)
            : value.ToString(format, CultureInfo.InvariantCulture);
        _values[key.Trim()] = TemplateDataValue.FromNumber((double)value, text);
        return this;
    }

    /// <summary>Sets a boolean flag value for <paramref name="key"/>.</summary>
    /// <param name="key">Case-insensitive binding key.</param>
    /// <param name="value">Boolean flag value.</param>
    public TemplateDataModel Set(string key, bool value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _values[key.Trim()] = TemplateDataValue.FromBoolean(value);
        return this;
    }

    /// <summary>Sets an explicit <see cref="TemplateDataValue"/> for <paramref name="key"/>.</summary>
    /// <param name="key">Case-insensitive binding key.</param>
    /// <param name="value">Strongly-typed value node.</param>
    public TemplateDataModel Set(string key, TemplateDataValue value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(value);
        _values[key.Trim()] = value;
        return this;
    }

    /// <summary>Sets a nested object map for <paramref name="key"/> via fluent configuration.</summary>
    /// <param name="key">Case-insensitive object key (referenced via <c>{{Key.Child}}</c>).</param>
    /// <param name="configure">Callback populating child keys.</param>
    public TemplateDataModel SetObject(string key, Action<TemplateDataModel> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(configure);
        var nested = Create();
        configure(nested);
        _values[key.Trim()] = TemplateDataValue.FromObject(nested);
        return this;
    }

    /// <summary>Sets a pre-built nested <see cref="TemplateDataModel"/> for <paramref name="key"/>.</summary>
    /// <param name="key">Case-insensitive object key.</param>
    /// <param name="value">Nested data model.</param>
    public TemplateDataModel SetObject(string key, TemplateDataModel value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(value);
        _values[key.Trim()] = TemplateDataValue.FromObject(value);
        return this;
    }

    /// <summary>Sets an image payload from raw encoded bytes for <c>{{image:Key}}</c> placeholders.</summary>
    /// <param name="key">Case-insensitive image key.</param>
    /// <param name="imageBytes">Raw encoded image bytes.</param>
    /// <param name="widthInches">Optional explicit target width in inches.</param>
    /// <param name="heightInches">Optional explicit target height in inches.</param>
    /// <param name="altText">Optional accessibility description.</param>
    /// <param name="effects">Optional blending, masking, rough-edge, or DrawingML effects.</param>
    public TemplateDataModel SetImage(
        string key,
        byte[] imageBytes,
        double? widthInches = null,
        double? heightInches = null,
        string? altText = null,
        DocumentImageEffectOptions? effects = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _values[key.Trim()] = TemplateDataValue.FromImage(imageBytes, widthInches, heightInches, altText, effects);
        return this;
    }

    /// <summary>Sets an image payload loaded from a disk file for <c>{{image:Key}}</c> placeholders.</summary>
    /// <param name="key">Case-insensitive image key.</param>
    /// <param name="imagePath">Path to an image file on disk.</param>
    /// <param name="widthInches">Optional explicit target width in inches.</param>
    /// <param name="heightInches">Optional explicit target height in inches.</param>
    /// <param name="altText">Optional accessibility description.</param>
    /// <param name="effects">Optional blending, masking, rough-edge, or DrawingML effects.</param>
    public TemplateDataModel SetImage(
        string key,
        string imagePath,
        double? widthInches = null,
        double? heightInches = null,
        string? altText = null,
        DocumentImageEffectOptions? effects = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        return SetImage(key, File.ReadAllBytes(imagePath), widthInches, heightInches, altText, effects);
    }

    /// <summary>Sets a list sequence configured through a fluent <see cref="TemplateDataListBuilder"/>.</summary>
    /// <param name="key">Case-insensitive list key (referenced via <c>{{#Key}}...{{/Key}}</c>).</param>
    /// <param name="configure">Callback adding list items.</param>
    public TemplateDataModel SetList(string key, Action<TemplateDataListBuilder> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new TemplateDataListBuilder();
        configure(builder);
        _values[key.Trim()] = TemplateDataValue.FromList(builder.Build());
        return this;
    }

    /// <summary>Sets a list sequence from pre-constructed <see cref="TemplateDataModel"/> items.</summary>
    /// <param name="key">Case-insensitive list key.</param>
    /// <param name="items">Sequence of item models.</param>
    public TemplateDataModel SetList(string key, IEnumerable<TemplateDataModel> items)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(items);
        var list = new List<TemplateDataValue>();
        foreach (TemplateDataModel item in items)
        {
            ArgumentNullException.ThrowIfNull(item);
            list.Add(TemplateDataValue.FromObject(item));
        }

        _values[key.Trim()] = TemplateDataValue.FromList(list.ToArray());
        return this;
    }

    /// <summary>Sets a list sequence of scalar strings in a single zero-allocation span call.</summary>
    /// <param name="key">Case-insensitive list key.</param>
    /// <param name="scalarItems">Scalar string items accessible via <c>{{.}}</c>.</param>
    public TemplateDataModel SetList(string key, params ReadOnlySpan<string> scalarItems)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var arr = new TemplateDataValue[scalarItems.Length];
        for (int i = 0; i < scalarItems.Length; i++)
        {
            arr[i] = TemplateDataValue.FromString(scalarItems[i]);
        }

        _values[key.Trim()] = TemplateDataValue.FromList(arr);
        return this;
    }

    /// <summary>Attempts to fetch a direct top-level value by key without dot-path traversal.</summary>
    /// <param name="key">Top-level key name.</param>
    /// <param name="value">Resolved value when present.</param>
    public bool TryGetValue(string key, out TemplateDataValue value)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            value = TemplateDataValue.Null;
            return false;
        }

        return TryGetDirect(key.AsSpan().Trim(), out value);
    }

    /// <summary>
    /// Resolves a direct or dot-separated nested path (e.g. <c>Customer.Address.City</c>) using zero-allocation span lookups.
    /// </summary>
    /// <param name="path">Binding key or dotted path.</param>
    /// <param name="value">Resolved value when found.</param>
    public bool TryResolve(string path, out TemplateDataValue value) =>
        TryResolve(path.AsSpan(), out value);

    /// <summary>
    /// Resolves a direct or dot-separated nested path from a <see cref="ReadOnlySpan{T}"/> without intermediate string allocations.
    /// </summary>
    /// <param name="path">Binding key or dotted path span.</param>
    /// <param name="value">Resolved value when found.</param>
    public bool TryResolve(ReadOnlySpan<char> path, out TemplateDataValue value)
    {
        ReadOnlySpan<char> remaining = path.Trim();
        if (remaining.IsEmpty)
        {
            value = TemplateDataValue.Null;
            return false;
        }

        // First allow an exact key match (even if a key itself contains a literal dot).
        if (TryGetDirect(remaining, out value))
        {
            return true;
        }

        int dotIndex = remaining.IndexOf('.');
        if (dotIndex < 0)
        {
            value = TemplateDataValue.Null;
            return false;
        }

        TemplateDataModel? current = this;
        while (current is not null)
        {
            dotIndex = remaining.IndexOf('.');
            if (dotIndex < 0)
            {
                return current.TryGetDirect(remaining.Trim(), out value);
            }

            ReadOnlySpan<char> segment = remaining[..dotIndex].Trim();
            remaining = remaining[(dotIndex + 1)..];
            if (segment.IsEmpty || !current.TryGetDirect(segment, out TemplateDataValue next))
            {
                value = TemplateDataValue.Null;
                return false;
            }

            if (next.Kind != TemplateValueKind.Object)
            {
                value = TemplateDataValue.Null;
                return false;
            }

            current = next.ObjectValue;
        }

        value = TemplateDataValue.Null;
        return false;
    }

    internal bool TryGetDirect(ReadOnlySpan<char> key, out TemplateDataValue value)
    {
        Dictionary<string, TemplateDataValue>.AlternateLookup<ReadOnlySpan<char>> lookup =
            _values.GetAlternateLookup<ReadOnlySpan<char>>();
        if (lookup.TryGetValue(key, out TemplateDataValue? found) && found is not null)
        {
            value = found;
            return true;
        }

        value = TemplateDataValue.Null;
        return false;
    }
}
