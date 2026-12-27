using System;
using System.IO;
using Morion.Document.Presentation;
using Morion.Document.Styling;

namespace Morion.Document.Templates;

/// <summary>
/// Non-destructive applier that writes an <see cref="OoxmlTheme"/> onto existing Word, PowerPoint, and Excel packages.
/// </summary>
public static class OoxmlThemeApplier
{
    internal const string DocxMainContentType = OoxmlThemeApplierShared.DocxMainContentType;
    internal const string DotxMainContentType = OoxmlThemeApplierShared.DotxMainContentType;
    internal const string PptxMainContentType = OoxmlThemeApplierShared.PptxMainContentType;
    internal const string PotxMainContentType = OoxmlThemeApplierShared.PotxMainContentType;
    internal const string PpsxMainContentType = OoxmlThemeApplierShared.PpsxMainContentType;
    internal const string XlsxMainContentType = OoxmlThemeApplierShared.XlsxMainContentType;
    internal const string XltxMainContentType = OoxmlThemeApplierShared.XltxMainContentType;

    /// <summary>Performs the apply theme to file operation.</summary>
    public static void ApplyThemeToFile(string inputPath, string outputPath, string themePresetOrPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(themePresetOrPath);
        ApplyThemeToFile(inputPath, outputPath, ResolveTheme(themePresetOrPath));
    }

    /// <summary>Performs the apply theme to file operation.</summary>
    public static void ApplyThemeToFile(string inputPath, string outputPath, OoxmlTheme theme)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ArgumentNullException.ThrowIfNull(theme);

        OoxmlFormatCatalog.ThrowIfMacroEnabled(inputPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputPath);

        TemplatePackage pkg = TemplatePackage.Open(inputPath, string.Empty);

        if (pkg.XmlParts.ContainsKey("word/document.xml"))
        {
            WordThemeApplier.ApplyToWord(pkg, theme);
            WordThemeApplier.SaveWordPackage(pkg, outputPath);
            return;
        }

        if (pkg.XmlParts.ContainsKey("ppt/presentation.xml"))
        {
            PresentationThemeApplier.ApplyToPresentation(pkg, theme);
            PresentationThemeApplier.SavePresentationPackage(pkg, outputPath);
            return;
        }

        if (pkg.XmlParts.ContainsKey("ppt/slides/slide1.xml"))
        {
            byte[] pptxBytes = SingleSlidePackageCodec.ConvertSldxToPptx(File.ReadAllBytes(inputPath));
            TemplatePackage deckPkg = TemplatePackage.Open(pptxBytes, "ppt/presentation.xml");
            PresentationThemeApplier.ApplyToPresentation(deckPkg, theme);
            PresentationThemeApplier.SavePresentationPackage(deckPkg, outputPath);
            return;
        }

        if (pkg.XmlParts.ContainsKey("xl/workbook.xml"))
        {
            WorkbookThemeApplier.ApplyToWorkbook(pkg, theme);
            WorkbookThemeApplier.SaveWorkbookPackage(pkg, outputPath);
            return;
        }

        throw new NotSupportedException($"Unsupported Office file for theme application: '{inputPath}'.");
    }

    internal static OoxmlTheme ResolveTheme(string presetNameOrPath) =>
        OoxmlThemeApplierShared.ResolveTheme(presetNameOrPath);

    internal static void ApplyToWord(TemplatePackage pkg, OoxmlTheme theme) =>
        WordThemeApplier.ApplyToWord(pkg, theme);

    internal static void ApplyToPresentation(TemplatePackage pkg, OoxmlTheme theme) =>
        PresentationThemeApplier.ApplyToPresentation(pkg, theme);

    internal static void ApplyToWorkbook(TemplatePackage pkg, OoxmlTheme theme) =>
        WorkbookThemeApplier.ApplyToWorkbook(pkg, theme);

    internal static void SaveWordPackage(TemplatePackage pkg, string path) =>
        WordThemeApplier.SaveWordPackage(pkg, path);

    internal static void SavePresentationPackage(TemplatePackage pkg, string path) =>
        PresentationThemeApplier.SavePresentationPackage(pkg, path);

    internal static void SaveWorkbookPackage(TemplatePackage pkg, string path) =>
        WorkbookThemeApplier.SaveWorkbookPackage(pkg, path);

    internal static byte[] BuildBytesWithMainContentType(TemplatePackage pkg, string mainPartPath, string contentType) =>
        OoxmlThemeApplierShared.BuildBytesWithMainContentType(pkg, mainPartPath, contentType);

    internal static void WriteUtf8File(string path, string content) =>
        OoxmlThemeApplierShared.WriteUtf8File(path, content);

    internal static void WriteBinaryFile(string path, byte[] bytes) =>
        OoxmlThemeApplierShared.WriteBinaryFile(path, bytes);
}
