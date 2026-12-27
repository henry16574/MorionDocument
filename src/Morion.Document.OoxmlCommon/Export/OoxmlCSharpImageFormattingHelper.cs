using Morion.Document.Templates;

namespace Morion.Document.Export;

/// <summary>
/// OOXML package helpers separated from <see cref="CSharpCodeFormattingHelper"/> so pure-PDF exporters stay free of <see cref="TemplatePackage"/>.
/// </summary>
internal static class OoxmlCSharpImageFormattingHelper
{
    public static void ExtractFullCoreMetadata(
        TemplatePackage pkg,
        out string? title,
        out string? author,
        out string? subject,
        out string? keywords,
        out string? description,
        out string? category)
    {
        title = null;
        author = null;
        subject = null;
        keywords = null;
        description = null;
        category = null;

        if (!pkg.XmlParts.TryGetValue("docProps/core.xml", out var coreDoc) || coreDoc.Root is null)
        {
            return;
        }

        foreach (var el in coreDoc.Root.Elements())
        {
            switch (el.Name.LocalName)
            {
                case "title": title = el.Value; break;
                case "creator": author = el.Value; break;
                case "subject": subject = el.Value; break;
                case "keywords": keywords = el.Value; break;
                case "description": description = el.Value; break;
                case "category": category = el.Value; break;
            }
        }
    }
}
