using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Styling;

namespace Morion.Document.Templates;

/// <summary>
/// Shared Content-Type constants, package persistence helpers, and DrawingML theme-part patchers
/// used by <c>WordThemeApplier</c>, <c>PresentationThemeApplier</c>, and <c>WorkbookThemeApplier</c>.
/// </summary>
internal static class OoxmlThemeApplierShared
{
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    internal const string RelTheme = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/theme";
    internal const string ThemeContentType = "application/vnd.openxmlformats-officedocument.theme+xml";

    internal const string DocxMainContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml";
    internal const string DotxMainContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.template.main+xml";
    internal const string PptxMainContentType = "application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml";
    internal const string PotxMainContentType = "application/vnd.openxmlformats-officedocument.presentationml.template.main+xml";
    internal const string PpsxMainContentType = "application/vnd.openxmlformats-officedocument.presentationml.slideshow.main+xml";
    internal const string XlsxMainContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml";
    internal const string XltxMainContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.template.main+xml";

    internal static OoxmlTheme ResolveTheme(string presetNameOrPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(presetNameOrPath);
        return OoxmlThemePresets.TryGetByName(presetNameOrPath, out OoxmlTheme? preset)
            ? preset
            : File.Exists(presetNameOrPath)
                ? OoxmlTheme.Load(presetNameOrPath)
                : OoxmlTheme.FromPreset(presetNameOrPath);
    }

    internal static byte[] BuildBytesWithMainContentType(TemplatePackage pkg, string mainPartPath, string contentType)
    {
        string? previous = pkg.GetOverrideContentType(mainPartPath);
        if (string.Equals(previous, contentType, StringComparison.Ordinal))
        {
            return pkg.ToBytes();
        }

        try
        {
            pkg.SetMainPartContentType(mainPartPath, contentType);
            return pkg.ToBytes();
        }
        finally
        {
            if (previous is not null)
            {
                pkg.SetMainPartContentType(mainPartPath, previous);
            }
            else
            {
                pkg.RemoveOverrideContentType(mainPartPath);
            }
        }
    }

    internal static void WriteUtf8File(string path, string content)
    {
        EnsureParentDirectory(path);
        File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    internal static void WriteBinaryFile(string path, byte[] bytes)
    {
        EnsureParentDirectory(path);
        File.WriteAllBytes(path, bytes);
    }

    internal static void PatchDrawingMlThemeInPlace(XDocument existingThemeDoc, OoxmlTheme theme)
    {
        XDocument freshDoc = OoxmlThemeXmlCodec.BuildDrawingMlThemeXml(theme);
        XElement existingRoot = existingThemeDoc.Root!;
        XElement freshRoot = freshDoc.Root!;

        existingRoot.SetAttributeValue("name", theme.Name);

        XElement? freshElements = freshRoot.Element(A + "themeElements");
        if (freshElements is null)
        {
            return;
        }

        XElement? existingElements = existingRoot.Elements().FirstOrDefault(e => e.Name.LocalName == "themeElements");
        if (existingElements is null)
        {
            existingRoot.AddFirst(new XElement(freshElements));
            return;
        }

        XElement? freshClrScheme = freshElements.Element(A + "clrScheme");
        if (freshClrScheme is not null)
        {
            XElement? existingClr = existingElements.Elements().FirstOrDefault(e => e.Name.LocalName == "clrScheme");
            if (existingClr is not null)
            {
                existingClr.ReplaceWith(new XElement(freshClrScheme));
            }
            else
            {
                existingElements.AddFirst(new XElement(freshClrScheme));
            }
        }

        XElement? freshFontScheme = freshElements.Element(A + "fontScheme");
        if (freshFontScheme is not null)
        {
            XElement? existingFont = existingElements.Elements().FirstOrDefault(e => e.Name.LocalName == "fontScheme");
            if (existingFont is not null)
            {
                existingFont.ReplaceWith(new XElement(freshFontScheme));
            }
            else
            {
                XElement? clrAfter = existingElements.Elements().FirstOrDefault(e => e.Name.LocalName == "clrScheme");
                if (clrAfter is not null)
                {
                    clrAfter.AddAfterSelf(new XElement(freshFontScheme));
                }
                else
                {
                    existingElements.AddFirst(new XElement(freshFontScheme));
                }
            }
        }

        if (existingElements.Elements().All(e => e.Name.LocalName != "fmtScheme"))
        {
            XElement? freshFmtScheme = freshElements.Element(A + "fmtScheme");
            if (freshFmtScheme is not null)
            {
                XElement? fontAfter = existingElements.Elements().FirstOrDefault(e => e.Name.LocalName == "fontScheme");
                if (fontAfter is not null)
                {
                    fontAfter.AddAfterSelf(new XElement(freshFmtScheme));
                }
                else
                {
                    existingElements.Add(new XElement(freshFmtScheme));
                }
            }
        }
    }

    internal static void EnsureThemePart(
        TemplatePackage pkg,
        string mainPartPath,
        string themePartPath,
        string relTargetFromMain,
        OoxmlTheme theme)
    {
        if (pkg.XmlParts.TryGetValue(themePartPath, out XDocument? existingThemeDoc) &&
            existingThemeDoc.Root is not null &&
            existingThemeDoc.Root.Name.LocalName == "theme")
        {
            PatchDrawingMlThemeInPlace(existingThemeDoc, theme);
        }
        else
        {
            pkg.XmlParts[themePartPath] = OoxmlThemeXmlCodec.BuildDrawingMlThemeXml(theme);
        }

        pkg.SetOverrideContentType(themePartPath, ThemeContentType);

        XDocument relsDoc = pkg.GetOrCreateRels(mainPartPath);
        List<XElement> themeRels = relsDoc.Descendants()
            .Where(e => e.Name.LocalName == "Relationship" &&
                        string.Equals((string?)e.Attribute("Type"), RelTheme, StringComparison.Ordinal))
            .ToList();

        if (themeRels.Count == 0)
        {
            pkg.AddRelationship(mainPartPath, RelTheme, relTargetFromMain);
            return;
        }

        if (!string.Equals((string?)themeRels[0].Attribute("Target"), relTargetFromMain, StringComparison.Ordinal))
        {
            themeRels[0].SetAttributeValue("Target", relTargetFromMain);
        }

        for (int i = 1; i < themeRels.Count; i++)
        {
            themeRels[i].Remove();
        }
    }

    private static void EnsureParentDirectory(string path)
    {
        string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
    }
}
