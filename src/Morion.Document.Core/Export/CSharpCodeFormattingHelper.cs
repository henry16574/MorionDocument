using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Morion.Document.Export;

internal static class CSharpCodeFormattingHelper
{
    private static readonly FrozenSet<string> CSharpKeywords = FrozenSet.ToFrozenSet(
    [
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked",
        "class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else",
        "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for",
        "foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock",
        "long", "namespace", "new", "null", "object", "operator", "out", "override", "params",
        "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short",
        "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true",
        "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual",
        "void", "volatile", "while"
    ], StringComparer.Ordinal);

    public static string Indent(int spaces) => new(' ', Math.Clamp(spaces, 1, 8));

    public static string EscapeString(string? value)
    {
        if (value is null)
        {
            return "null";
        }

        var sb = new StringBuilder(value.Length + 8);
        sb.Append('"');
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\r': sb.Append("\\r"); break;
                case '\n': sb.Append("\\n"); break;
                case '\t': sb.Append("\\t"); break;
                case '\0': sb.Append("\\0"); break;
                case '\u2028': sb.Append("\\u2028"); break;
                case '\u2029': sb.Append("\\u2029"); break;
                default:
                    if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
                    {
                        sb.Append(c).Append(value[++i]);
                    }
                    else if (char.IsControl(c) || char.IsSurrogate(c))
                    {
                        sb.Append(CultureInfo.InvariantCulture, $"\\u{(int)c:X4}");
                    }
                    else
                    {
                        sb.Append(c);
                    }
                    break;
            }
        }
        sb.Append('"');
        return sb.ToString();
    }

    public static string FormatDouble(double value, int decimals = 2)
    {
        if (!double.IsFinite(value))
        {
            return "0.0";
        }

        double rounded = Math.Round(value, decimals, MidpointRounding.AwayFromZero);
        if (Math.Abs(rounded) < 1e-9)
        {
            rounded = 0.0;
        }

        string formatted = rounded.ToString("0.####", CultureInfo.InvariantCulture);
        if (!formatted.Contains('.', StringComparison.Ordinal))
        {
            formatted += ".0";
        }
        return formatted;
    }

    public static string FormatInt(int value) => value.ToString(CultureInfo.InvariantCulture);

    public static string SanitizeIdentifier(string? candidate, string fallback)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return fallback;
        }

        var sb = new StringBuilder(candidate.Length);
        foreach (char c in candidate.Trim())
        {
            if (sb.Length == 0)
            {
                if (char.IsLetter(c) || c == '_')
                {
                    sb.Append(c);
                }
                else if (char.IsDigit(c))
                {
                    sb.Append('_').Append(c);
                }
            }
            else if (char.IsLetterOrDigit(c) || c == '_')
            {
                sb.Append(c);
            }
        }

        if (sb.Length == 0)
        {
            return fallback;
        }

        string id = sb.ToString();
        return CSharpKeywords.Contains(id) ? "@" + id : id;
    }

    public static string SanitizeNamespace(string? candidate, string fallback)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return fallback;
        }

        string[] segments = candidate.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (segments.Length == 0)
        {
            return fallback;
        }

        var clean = new List<string>(segments.Length);
        foreach (string seg in segments)
        {
            clean.Add(SanitizeIdentifier(seg, "Segment"));
        }

        return string.Join('.', clean);
    }

    public static bool RegisterImageAsset(
        List<DocumentCSharpAsset> assets,
        byte[] rawBytes,
        DocumentCSharpExportOptions options,
        out string? csharpExpression,
        out string? placeholderComment,
        out bool usesFileIo,
        List<string>? warnings = null)
    {
        OoxmlImageInfo info;
        try
        {
            info = OoxmlImageHelper.Inspect(rawBytes);
        }
        catch (Exception ex)
        {
            warnings?.Add($"Skipped unreadable embedded image payload ({rawBytes.Length} bytes): {ex.Message}");
            csharpExpression = null;
            placeholderComment = $"// [Skipped unreadable image ({rawBytes.Length.ToString(CultureInfo.InvariantCulture)} bytes)]";
            usesFileIo = false;
            return false;
        }

        int index = assets.Count + 1;
        string ext = info.Extension.TrimStart('.');
        if (string.IsNullOrWhiteSpace(ext))
        {
            ext = "png";
        }

        string fileName = string.Create(CultureInfo.InvariantCulture, $"img_{index:D2}.{ext}");
        string relDir = string.IsNullOrWhiteSpace(options.AssetsDirectoryName)
            ? "assets"
            : options.AssetsDirectoryName.Trim().Replace('\\', '/').Trim('/');
        string relativePath = string.IsNullOrEmpty(relDir) ? fileName : $"{relDir}/{fileName}";

        switch (options.ImageMode)
        {
            case DocumentCSharpImageMode.ExternalFileReference:
                assets.Add(new DocumentCSharpAsset(relativePath, fileName, info.ContentType, rawBytes, info.WidthPx, info.HeightPx));
                csharpExpression = $"File.ReadAllBytes({EscapeString(relativePath)})";
                placeholderComment = null;
                usesFileIo = true;
                return true;

            case DocumentCSharpImageMode.EmbeddedBase64:
                csharpExpression = $"Convert.FromBase64String({EscapeString(Convert.ToBase64String(rawBytes))})";
                placeholderComment = null;
                usesFileIo = false;
                return true;

            default:
                csharpExpression = null;
                placeholderComment = string.Create(
                    CultureInfo.InvariantCulture,
                    $"// [Image placeholder: {fileName} ({info.WidthPx}x{info.HeightPx} px, {info.ContentType})]");
                usesFileIo = false;
                return false;
        }
    }

    public static void EmitMetadataChain(
        StringBuilder sb,
        string builderVar,
        DocumentCSharpExportOptions options,
        string? title,
        string? author,
        string? subject,
        string? keywords = null,
        string? description = null,
        string? category = null)
    {
        if (!options.IncludeMetadata)
        {
            return;
        }

        var parts = new List<string>(6);
        if (!string.IsNullOrWhiteSpace(title)) parts.Add($".Title({EscapeString(title.Trim())})");
        if (!string.IsNullOrWhiteSpace(author)) parts.Add($".Author({EscapeString(author.Trim())})");
        if (!string.IsNullOrWhiteSpace(subject)) parts.Add($".Subject({EscapeString(subject.Trim())})");
        if (!string.IsNullOrWhiteSpace(keywords)) parts.Add($".Keywords({EscapeString(keywords.Trim())})");
        if (!string.IsNullOrWhiteSpace(description)) parts.Add($".Description({EscapeString(description.Trim())})");
        if (!string.IsNullOrWhiteSpace(category)) parts.Add($".Category({EscapeString(category.Trim())})");

        if (parts.Count == 0)
        {
            return;
        }

        sb.Append(builderVar)
          .Append(".WithMetadata(m => m")
          .Append(string.Concat(parts))
          .AppendLine(");");
    }

    public static string WrapDocumentCode(
        DocumentCSharpExportOptions options,
        DocumentCSharpSourceKind kind,
        IReadOnlyCollection<string> extraUsings,
        bool usesFileIo,
        string bodyStatements,
        string builderVarName,
        string defaultOutputFileName)
    {
        string normalizedBody = bodyStatements.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n');

        if (options.CodeStyle == DocumentCSharpCodeStyle.MethodBodySnippet)
        {
            var snippet = new StringBuilder(normalizedBody.Length + 64);
            snippet.Append(normalizedBody).Append('\n');
            snippet.Append(CultureInfo.InvariantCulture, $"byte[] documentBytes = {builderVarName}.ToBytes();").Append('\n');
            return snippet.ToString();
        }

        var usings = new SortedSet<string>(StringComparer.Ordinal)
        {
            "System",
            "Morion.Document"
        };
        if (usesFileIo || options.CodeStyle == DocumentCSharpCodeStyle.TopLevelProgram)
        {
            usings.Add("System.IO");
        }
        foreach (string u in extraUsings)
        {
            if (!string.IsNullOrWhiteSpace(u))
            {
                usings.Add(u.Trim());
            }
        }

        var sb = new StringBuilder(normalizedBody.Length + 512);
        foreach (string u in usings)
        {
            sb.Append("using ").Append(u).Append(";\n");
        }
        sb.Append('\n');

        if (options.CodeStyle == DocumentCSharpCodeStyle.TopLevelProgram)
        {
            if (options.IncludeComments)
            {
                sb.Append(CultureInfo.InvariantCulture, $"// Top-level Morion.Document generator ({kind})\n");
            }
            sb.Append(normalizedBody).Append('\n');
            sb.Append(CultureInfo.InvariantCulture, $"{builderVarName}.Save({EscapeString(defaultOutputFileName)});").Append('\n');
            return sb.ToString();
        }

        string indent1 = Indent(options.IndentSize);
        string indent2 = indent1 + indent1;
        string ns = SanitizeNamespace(options.Namespace, "GeneratedDocuments");
        string cls = SanitizeIdentifier(options.ClassName, "GeneratedDocumentFactory");
        string method = SanitizeIdentifier(options.MethodName, "Build");

        sb.Append("namespace ").Append(ns).Append(";\n\n");
        sb.Append("public static class ").Append(cls).Append('\n');
        sb.Append("{\n");
        sb.Append(indent1).Append("public static byte[] ").Append(method).Append("()\n");
        sb.Append(indent1).Append("{\n");

        string[] lines = normalizedBody.Split('\n');
        foreach (string line in lines)
        {
            if (line.Length == 0)
            {
                sb.Append('\n');
            }
            else
            {
                sb.Append(indent2).Append(line).Append('\n');
            }
        }

        sb.Append(indent2).Append(CultureInfo.InvariantCulture, $"return {builderVarName}.ToBytes();\n");
        sb.Append(indent1).Append("}\n");
        sb.Append("}\n");
        return sb.ToString();
    }
}
