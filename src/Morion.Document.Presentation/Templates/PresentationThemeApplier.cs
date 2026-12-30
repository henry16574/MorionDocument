using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Presentation;
using Morion.Document.Styling;

namespace Morion.Document.Templates;

internal static class PresentationThemeApplier
{
    private static readonly XNamespace P = PresentationSupportXmlWriter.P;
    private static readonly XNamespace A = PresentationSupportXmlWriter.A;
    private static readonly XNamespace R = PresentationSupportXmlWriter.R;

    internal static void ApplyToPresentation(TemplatePackage pkg, OoxmlTheme theme)
    {
        ArgumentNullException.ThrowIfNull(pkg);
        ArgumentNullException.ThrowIfNull(theme);

        string primaryThemePath = ResolvePrimaryPresentationThemePath(pkg);
        UpdatePrimaryThemePart(
            pkg,
            "ppt/presentation.xml",
            primaryThemePath,
            TemplatePackage.BuildRelativeTarget("ppt", primaryThemePath),
            theme);

        foreach (string slidePart in pkg.XmlParts.Keys
            .Where(k => k.StartsWith("ppt/slides/slide", StringComparison.OrdinalIgnoreCase) &&
                        k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .ToList())
        {
            UpdateSlideBackground(pkg.XmlParts[slidePart], theme);
        }
    }

    internal static void SavePresentationPackage(TemplatePackage pkg, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);

        string ext = Path.GetExtension(path);
        if (string.Equals(ext, ".potx", StringComparison.OrdinalIgnoreCase))
        {
            pkg.SetMainPartContentType("ppt/presentation.xml", OoxmlThemeApplierShared.PotxMainContentType);
            pkg.Save(path);
            return;
        }

        if (string.Equals(ext, ".ppsx", StringComparison.OrdinalIgnoreCase))
        {
            pkg.SetMainPartContentType("ppt/presentation.xml", OoxmlThemeApplierShared.PpsxMainContentType);
            pkg.Save(path);
            return;
        }

        if (string.Equals(ext, ".sldx", StringComparison.OrdinalIgnoreCase))
        {
            byte[] sldxBytes = SingleSlidePackageCodec.ExportSlide(pkg.ToBytes(), 1);
            OoxmlThemeApplierShared.WriteBinaryFile(path, sldxBytes);
            return;
        }

        pkg.SetMainPartContentType("ppt/presentation.xml", OoxmlThemeApplierShared.PptxMainContentType);
        pkg.Save(path);
    }

    private static string ResolvePrimaryPresentationThemePath(TemplatePackage pkg)
    {
        if (pkg.XmlParts.TryGetValue("ppt/presentation.xml", out XDocument? presDoc) &&
            presDoc.Root is not null &&
            pkg.XmlParts.TryGetValue(TemplatePackage.BuildRelsPath("ppt/presentation.xml"), out XDocument? presRels) &&
            presRels.Root is not null)
        {
            XElement? firstMasterId = presDoc.Root.Element(P + "sldMasterIdLst")?.Elements(P + "sldMasterId").FirstOrDefault();
            string? masterRelId = (string?)firstMasterId?.Attribute(R + "id");
            if (!string.IsNullOrEmpty(masterRelId))
            {
                string? masterTarget = FindRelationshipTargetById(presRels, masterRelId);
                if (!string.IsNullOrEmpty(masterTarget))
                {
                    string masterPart = OoxmlPackageValidator.ResolveTargetPath("ppt", masterTarget);
                    string masterRelsPath = TemplatePackage.BuildRelsPath(masterPart);
                    if (pkg.XmlParts.TryGetValue(masterRelsPath, out XDocument? masterRels) && masterRels.Root is not null)
                    {
                        string? themeTarget = FindFirstRelationshipTargetByType(masterRels, OoxmlThemeApplierShared.RelTheme);
                        if (!string.IsNullOrEmpty(themeTarget))
                        {
                            string masterDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(masterRelsPath);
                            return OoxmlPackageValidator.ResolveTargetPath(masterDir, themeTarget);
                        }
                    }
                }
            }

            string? directThemeTarget = FindFirstRelationshipTargetByType(presRels, OoxmlThemeApplierShared.RelTheme);
            if (!string.IsNullOrEmpty(directThemeTarget))
            {
                return OoxmlPackageValidator.ResolveTargetPath("ppt", directThemeTarget);
            }
        }

        return "ppt/theme/theme1.xml";
    }

    private static string? FindRelationshipTargetById(XDocument relsDoc, string relId) =>
        (string?)relsDoc.Root?.Elements()
            .FirstOrDefault(e => e.Name.LocalName == "Relationship" &&
                                 string.Equals((string?)e.Attribute("Id"), relId, StringComparison.Ordinal))
            ?.Attribute("Target");

    private static string? FindFirstRelationshipTargetByType(XDocument relsDoc, string relType) =>
        (string?)relsDoc.Root?.Elements()
            .FirstOrDefault(e => e.Name.LocalName == "Relationship" &&
                                 string.Equals((string?)e.Attribute("Type"), relType, StringComparison.Ordinal))
            ?.Attribute("Target");

    private static void UpdatePrimaryThemePart(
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
            OoxmlThemeApplierShared.PatchDrawingMlThemeInPlace(existingThemeDoc, theme);
            pkg.SetOverrideContentType(themePartPath, OoxmlThemeApplierShared.ThemeContentType);
            return;
        }

        OoxmlThemeApplierShared.EnsureThemePart(pkg, mainPartPath, themePartPath, relTargetFromMain, theme);
    }

    private static void UpdateSlideBackground(XDocument slideDoc, OoxmlTheme theme)
    {
        XElement? cSld = slideDoc.Root?.Element(P + "cSld");
        if (cSld is null)
        {
            return;
        }

        XElement? existingBg = cSld.Element(P + "bg");
        // Respect master/layout background inheritance when the slide has no explicit override.
        if (existingBg is null)
        {
            return;
        }

        // Respect theme-bound <p:bgRef> references, which automatically follow the updated theme.
        if (existingBg.Element(P + "bgRef") is not null)
        {
            return;
        }

        XElement? existingBgPr = existingBg.Element(P + "bgPr");
        if (existingBgPr is null || existingBgPr.Element(A + "blipFill") is not null)
        {
            return;
        }

        // Preserve scheme-bound fills (<a:schemeClr>) so they automatically follow the updated theme palette.
        if (existingBgPr.Element(A + "solidFill")?.Element(A + "schemeClr") is not null ||
            existingBgPr.Element(A + "gradFill")?.Descendants(A + "schemeClr").Any() == true)
        {
            return;
        }

        string startHex = theme.Styles.DefaultPageBackgroundHex ?? theme.Colors.Canvas;
        XElement fillElem;
        if (!string.IsNullOrWhiteSpace(theme.Styles.DefaultSlideGradientEndHex))
        {
            double deg = double.IsFinite(theme.Styles.DefaultSlideGradientAngle) ? theme.Styles.DefaultSlideGradientAngle : 0.0;
            double normDeg = ((deg % 360.0) + 360.0) % 360.0;
            int ang = (int)Math.Round(normDeg * 60000.0) % 21600000;
            fillElem = new XElement(A + "gradFill",
                new XElement(A + "gsLst",
                    new XElement(A + "gs", new XAttribute("pos", "0"),
                        new XElement(A + "srgbClr", new XAttribute("val", startHex))),
                    new XElement(A + "gs", new XAttribute("pos", "100000"),
                        new XElement(A + "srgbClr", new XAttribute("val", theme.Styles.DefaultSlideGradientEndHex)))),
                new XElement(A + "lin",
                    new XAttribute("ang", ang.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("scaled", "1")));
        }
        else
        {
            fillElem = new XElement(A + "solidFill", new XElement(A + "srgbClr", new XAttribute("val", startHex)));
        }

        var newBg = new XElement(P + "bg",
            new XElement(P + "bgPr", fillElem, new XElement(A + "effectLst")));

        existingBg.Remove();
        cSld.AddFirst(newBg);
    }
}
