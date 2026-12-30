using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.IO;
using System.Xml.Linq;

namespace Morion.Document;

/// <summary>
/// Catalog of supported non-macro Microsoft Open XML formats, main part content types,
/// and strict macro/legacy binary exclusion guards.
/// </summary>
public static class OoxmlFormatCatalog
{
    private static readonly FrozenSet<string> SupportedExtensionSet = new[]
    {
        ".docx",
        ".dotx",
        ".xml",
        ".xlsx",
        ".xltx",
        ".pptx",
        ".potx",
        ".ppsx",
        ".sldx",
        ".thmx"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> MacroEnabledExtensionSet = new[]
    {
        ".docm",
        ".dotm",
        ".xlsm",
        ".xltm",
        ".xlam",
        ".pptm",
        ".potm",
        ".ppam",
        ".ppsm",
        ".sldm",
        ".xlsb"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<string, OoxmlPackageFormat> ExtensionFormatMap =
        new Dictionary<string, OoxmlPackageFormat>(StringComparer.OrdinalIgnoreCase)
        {
            [".docx"] = OoxmlPackageFormat.Docx,
            [".dotx"] = OoxmlPackageFormat.Dotx,
            [".xml"] = OoxmlPackageFormat.WordFlatOpcXml,
            [".xlsx"] = OoxmlPackageFormat.Xlsx,
            [".xltx"] = OoxmlPackageFormat.Xltx,
            [".pptx"] = OoxmlPackageFormat.Pptx,
            [".potx"] = OoxmlPackageFormat.Potx,
            [".ppsx"] = OoxmlPackageFormat.Ppsx,
            [".sldx"] = OoxmlPackageFormat.Sldx,
            [".thmx"] = OoxmlPackageFormat.Thmx
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>Read-only set of supported non-macro Open XML file extensions.</summary>
    public static IReadOnlySet<string> SupportedExtensions => SupportedExtensionSet;

    /// <summary>Read-only set of strictly prohibited macro-enabled and legacy binary Office extensions.</summary>
    public static IReadOnlySet<string> MacroEnabledExtensions => MacroEnabledExtensionSet;

    /// <summary>Returns <see langword="true"/> when <paramref name="pathOrExtension"/> matches a prohibited macro-enabled or legacy binary format.</summary>
    public static bool IsMacroEnabledExtension(string? pathOrExtension)
    {
        ReadOnlySpan<char> ext = NormalizeExtensionSpan(pathOrExtension);
        if (ext.IsEmpty)
        {
            return false;
        }

        var lookup = MacroEnabledExtensionSet.GetAlternateLookup<ReadOnlySpan<char>>();
        if (ext[0] == '.')
        {
            return lookup.Contains(ext);
        }

        if (ext.Length <= 15)
        {
            Span<char> prefixed = stackalloc char[ext.Length + 1];
            prefixed[0] = '.';
            ext.CopyTo(prefixed[1..]);
            return lookup.Contains(prefixed);
        }

        return MacroEnabledExtensionSet.Contains(string.Concat(".", ext));
    }

    /// <summary>Throws <see cref="NotSupportedException"/> if <paramref name="pathOrExtension"/> represents a prohibited macro-enabled format.</summary>
    public static void ThrowIfMacroEnabled(string? pathOrExtension)
    {
        if (IsMacroEnabledExtension(pathOrExtension))
        {
            string ext = NormalizeExtension(pathOrExtension);
            throw new NotSupportedException(
                $"Macro-enabled or legacy binary Office format '{ext}' is strictly prohibited. Only non-macro Open XML formats are supported.");
        }
    }

    /// <summary>Maps a file path or extension to its corresponding <see cref="OoxmlPackageFormat"/>, or <see langword="null"/> if unrecognized.</summary>
    public static OoxmlPackageFormat? DetectFormatFromExtension(string? pathOrExtension)
    {
        ReadOnlySpan<char> ext = NormalizeExtensionSpan(pathOrExtension);
        if (ext.IsEmpty)
        {
            return null;
        }

        var lookup = ExtensionFormatMap.GetAlternateLookup<ReadOnlySpan<char>>();
        if (ext[0] == '.')
        {
            return lookup.TryGetValue(ext, out OoxmlPackageFormat fmt) ? fmt : null;
        }

        if (ext.Length <= 15)
        {
            Span<char> prefixed = stackalloc char[ext.Length + 1];
            prefixed[0] = '.';
            ext.CopyTo(prefixed[1..]);
            return lookup.TryGetValue(prefixed, out OoxmlPackageFormat stackFmt) ? stackFmt : null;
        }

        return ExtensionFormatMap.TryGetValue(string.Concat(".", ext), out OoxmlPackageFormat prefixedFmt)
            ? prefixedFmt
            : null;
    }

    /// <summary>Returns the high-level <see cref="OoxmlDocumentKind"/> corresponding to <paramref name="format"/>.</summary>
    public static OoxmlDocumentKind GetDocumentKind(OoxmlPackageFormat format) => format switch
    {
        OoxmlPackageFormat.Docx or OoxmlPackageFormat.Dotx or OoxmlPackageFormat.WordFlatOpcXml => OoxmlDocumentKind.Word,
        OoxmlPackageFormat.Xlsx or OoxmlPackageFormat.Xltx => OoxmlDocumentKind.Spreadsheet,
        OoxmlPackageFormat.Pptx or OoxmlPackageFormat.Potx or OoxmlPackageFormat.Ppsx => OoxmlDocumentKind.Presentation,
        OoxmlPackageFormat.Sldx => OoxmlDocumentKind.PresentationSlide,
        OoxmlPackageFormat.Thmx => OoxmlDocumentKind.Theme,
        _ => OoxmlDocumentKind.Unknown
    };

    /// <summary>Returns the ECMA-376 OPC main part content type string for <paramref name="format"/>.</summary>
    public static string GetMainPartContentType(OoxmlPackageFormat format) => format switch
    {
        OoxmlPackageFormat.Docx or OoxmlPackageFormat.WordFlatOpcXml =>
            "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml",
        OoxmlPackageFormat.Dotx =>
            "application/vnd.openxmlformats-officedocument.wordprocessingml.template.main+xml",
        OoxmlPackageFormat.Xlsx =>
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml",
        OoxmlPackageFormat.Xltx =>
            "application/vnd.openxmlformats-officedocument.spreadsheetml.template.main+xml",
        OoxmlPackageFormat.Pptx =>
            "application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml",
        OoxmlPackageFormat.Potx =>
            "application/vnd.openxmlformats-officedocument.presentationml.template.main+xml",
        OoxmlPackageFormat.Ppsx =>
            "application/vnd.openxmlformats-officedocument.presentationml.slideshow.main+xml",
        OoxmlPackageFormat.Sldx =>
            "application/vnd.openxmlformats-officedocument.presentationml.slide+xml",
        OoxmlPackageFormat.Thmx =>
            "application/vnd.openxmlformats-officedocument.theme+xml",
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unknown Open XML package format.")
    };

    /// <summary>Determines whether any package part path or <c>[Content_Types].xml</c> declaration indicates VBA macro content.</summary>
    public static bool HasMacroParts(IEnumerable<string> partNames, XDocument? contentTypesDoc = null)
    {
        ArgumentNullException.ThrowIfNull(partNames);

        foreach (string rawPart in partNames)
        {
            if (IsMacroPartName(rawPart))
            {
                return true;
            }
        }

        if (contentTypesDoc?.Root is not null)
        {
            foreach (XElement elem in contentTypesDoc.Root.Elements())
            {
                string? ct = (string?)elem.Attribute("ContentType");
                if (IsMacroContentType(ct))
                {
                    return true;
                }
            }
        }

        return false;
    }

    internal static bool IsMacroPartName(string? partName)
    {
        if (string.IsNullOrWhiteSpace(partName))
        {
            return false;
        }

        string norm = partName.Replace('\\', '/').TrimStart('/');
        string fileName = Path.GetFileName(norm);
        return string.Equals(fileName, "vbaProject.bin", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, "vbaData.xml", StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, "vbaProjectSignature.bin", StringComparison.OrdinalIgnoreCase)
            || norm.Contains("vbaProject", StringComparison.OrdinalIgnoreCase)
            || norm.Contains("vbaData.xml", StringComparison.OrdinalIgnoreCase)
            || norm.StartsWith("xl/macrosheets/", StringComparison.OrdinalIgnoreCase)
            || norm.Contains("/macrosheets/", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsMacroContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return false;
        }

        return contentType.Contains("macroEnabled", StringComparison.OrdinalIgnoreCase)
            || contentType.Contains("vbaProject", StringComparison.OrdinalIgnoreCase)
            || contentType.Contains("vbaData", StringComparison.OrdinalIgnoreCase)
            || contentType.Contains("macrosheet", StringComparison.OrdinalIgnoreCase);
    }

    private static ReadOnlySpan<char> NormalizeExtensionSpan(string? pathOrExtension)
    {
        if (string.IsNullOrWhiteSpace(pathOrExtension))
        {
            return ReadOnlySpan<char>.Empty;
        }

        ReadOnlySpan<char> trimmed = pathOrExtension.AsSpan().Trim().TrimEnd([' ', '\t', '\r', '\n', '.']);
        if (trimmed.IsEmpty)
        {
            return ReadOnlySpan<char>.Empty;
        }

        if (!trimmed.Contains('/') && !trimmed.Contains('\\') && !trimmed.Contains(':'))
        {
            int dot = trimmed.LastIndexOf('.');
            return dot >= 0 ? trimmed[dot..] : trimmed;
        }

        return Path.GetExtension(trimmed);
    }

    private static string NormalizeExtension(string? pathOrExtension)
    {
        ReadOnlySpan<char> span = NormalizeExtensionSpan(pathOrExtension);
        if (span.IsEmpty)
        {
            return string.Empty;
        }

        return span[0] == '.' ? span.ToString() : "." + span.ToString();
    }
}
