using System;
using System.Collections.Generic;
using System.IO;
using Morion.Document.Equations;
using Morion.Document.Styling;

namespace Morion.Document.Word;

internal abstract record WordBlock;
internal sealed record WordParagraphBlock(WordParagraphBuilder Paragraph) : WordBlock;
internal sealed record WordTableBlock(WordTableBuilder Table) : WordBlock;
internal sealed record WordImageBlock(byte[] Bytes, OoxmlImageInfo Info, WordImageBuilder Options) : WordBlock;
internal sealed record WordPageBreakBlock : WordBlock;
internal sealed record WordEquationBlock(string Latex, MathEquationOptions Options) : WordBlock;

/// <summary>
/// Fluent builder for multi-level bulleted or numbered Word lists.
/// </summary>
public sealed class WordListBuilder
{
    internal List<(string Text, int Level)> Items { get; } = new();

    /// <summary>Performs the add item operation.</summary>
    public WordListBuilder AddItem(string text, int level = 0)
    {
        Items.Add((text, Math.Clamp(level, 0, 8)));
        return this;
    }
}

/// <summary>
/// Fluent builder for WordprocessingML (<c>.docx</c>) documents.
/// </summary>
public sealed partial class WordDocumentBuilder
{
    private static readonly string[] HeadingStyleIds = ["Heading1", "Heading1", "Heading2", "Heading3", "Heading4"];

    internal DocumentMetadata Metadata { get; } = new();
    internal WordPageSetup PageSetup { get; } = new();
    internal OoxmlTheme? Theme { get; private set; }
    internal string DefaultEastAsiaFont { get; private set; } = "Microsoft JhengHei";
    internal string DefaultAsciiFont { get; private set; } = "Segoe UI";
    internal double DefaultFontSizePt { get; private set; } = 10.5;
    internal string DefaultTextColorHex { get; private set; } = DocumentFluentPalette.TextPrimary;
    internal WordParagraphBuilder? HeaderParagraph { get; private set; }
    internal WordParagraphBuilder? FooterParagraph { get; private set; }
    internal DocumentWatermarkOptions? WatermarkOptions { get; set; }
    internal DocumentBackgroundOptions? BackgroundOptions { get; set; }
    internal bool HasBackground => BackgroundOptions is not null
        && (BackgroundOptions.ColorHex is not null || BackgroundOptions.ImageBytes is not null);
    internal List<WordBlock> Blocks { get; } = new();

    /// <summary>Performs the with metadata operation.</summary>
    public WordDocumentBuilder WithMetadata(Action<DocumentMetadata> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(Metadata);
        return this;
    }

    /// <summary>Performs the with page setup operation.</summary>
    public WordDocumentBuilder WithPageSetup(Action<WordPageSetup> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(PageSetup);
        return this;
    }

    /// <summary>Performs the with default font operation.</summary>
    public WordDocumentBuilder WithDefaultFont(
        string eastAsiaFont,
        string asciiFont,
        double fontSizePt = 10.5,
        string colorHex = DocumentFluentPalette.TextPrimary)
    {
        if (!double.IsFinite(fontSizePt) || !(fontSizePt > 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(fontSizePt), fontSizePt, "Default font size must be a positive finite number.");
        }

        DefaultEastAsiaFont = string.IsNullOrWhiteSpace(eastAsiaFont) ? "Microsoft JhengHei" : eastAsiaFont;
        DefaultAsciiFont = string.IsNullOrWhiteSpace(asciiFont) ? "Segoe UI" : asciiFont;
        DefaultFontSizePt = fontSizePt;
        DefaultTextColorHex = DocumentColor.NormalizeHex(colorHex);
        return this;
    }

    /// <summary>Performs the with header operation.</summary>
    public WordDocumentBuilder WithHeader(string text, TextAlignment align = TextAlignment.Right)
    {
        string color = Theme?.Colors.TextSecondary ?? DocumentFluentPalette.TextSecondary;
        var p = new WordParagraphBuilder().Align(align);
        AppendHeaderFooterTokens(p, text, 9.0, color);
        return SetCurrentSectionHeader(WordHeaderFooterType.Default, p);
    }

    /// <summary>Performs the with header operation.</summary>
    public WordDocumentBuilder WithHeader(Action<WordParagraphBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var p = new WordParagraphBuilder();
        configure(p);
        return SetCurrentSectionHeader(WordHeaderFooterType.Default, p);
    }

    /// <summary>Performs the with footer operation.</summary>
    public WordDocumentBuilder WithFooter(
        string text,
        TextAlignment align = TextAlignment.Center,
        bool includePageNumbers = false)
    {
        WordParagraphBuilder p = BuildStandardFooterParagraph(text, align, includePageNumbers, Theme);
        return SetCurrentSectionFooter(WordHeaderFooterType.Default, p);
    }

    /// <summary>Performs the with footer operation.</summary>
    public WordDocumentBuilder WithFooter(Action<WordParagraphBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var p = new WordParagraphBuilder();
        configure(p);
        return SetCurrentSectionFooter(WordHeaderFooterType.Default, p);
    }

    /// <summary>Performs the add title operation.</summary>
    public WordDocumentBuilder AddTitle(string text, string? colorHex = null)
    {
        string color = colorHex is null
            ? (Theme?.Colors.TextPrimary ?? DocumentFluentPalette.TextPrimary)
            : DocumentColor.NormalizeHex(colorHex, Theme?.Colors.TextPrimary ?? DocumentFluentPalette.TextPrimary);
        double size = Theme?.Typography.TitleSizePt ?? 22;
        var p = new WordParagraphBuilder
        {
            StyleId = "Title"
        };
        p.SpacingAfterPt(4).KeepNext();
        var r = new WordRunBuilder(text);
        r.Bold().FontSize(size).Color(color);
        if (Theme is not null)
        {
            r.FontFamily(Theme.Typography.HeadingFont, Theme.Typography.EastAsiaFont);
        }

        p.SetSingleRun(r);
        Blocks.Add(new WordParagraphBlock(p));
        return this;
    }

    /// <summary>Performs the add subtitle operation.</summary>
    public WordDocumentBuilder AddSubtitle(string text, string? colorHex = null)
    {
        string color = colorHex is null
            ? (Theme?.Colors.TextSecondary ?? DocumentFluentPalette.TextSecondary)
            : DocumentColor.NormalizeHex(colorHex, Theme?.Colors.TextSecondary ?? DocumentFluentPalette.TextSecondary);
        double size = Theme?.Typography.SubtitleSizePt ?? 12.5;
        var p = new WordParagraphBuilder
        {
            StyleId = "Subtitle"
        };
        p.SpacingAfterPt(12);
        var r = new WordRunBuilder(text);
        r.FontSize(size).Color(color);
        p.SetSingleRun(r);
        Blocks.Add(new WordParagraphBlock(p));
        return this;
    }

    /// <summary>Performs the add heading operation.</summary>
    public WordDocumentBuilder AddHeading(string text, int level = 1, string? bookmarkName = null)
    {
        int clamped = Math.Clamp(level, 1, 4);
        double size = Theme is not null
            ? clamped switch { 1 => Theme.Typography.H1SizePt, 2 => Theme.Typography.H2SizePt, 3 => Theme.Typography.H3SizePt, _ => Theme.Typography.H4SizePt }
            : clamped switch { 1 => 16, 2 => 13.5, 3 => 11.5, _ => 10.5 };
        string color = clamped == 1
            ? (Theme?.Colors.Primary ?? DocumentFluentPalette.BrandPrimary)
            : (Theme?.Colors.TextPrimary ?? DocumentFluentPalette.TextPrimary);

        var p = new WordParagraphBuilder
        {
            StyleId = HeadingStyleIds[clamped],
            OutlineLevel = clamped - 1
        };
        p.SpacingBeforePt(clamped == 1 ? 14 : 10).SpacingAfterPt(4).KeepNext();
        var r = new WordRunBuilder(text);
        r.Bold().FontSize(size).Color(color);
        if (Theme is not null)
        {
            r.FontFamily(Theme.Typography.HeadingFont, Theme.Typography.EastAsiaFont);
        }

        p.SetSingleRun(r);
        if (!string.IsNullOrWhiteSpace(bookmarkName))
        {
            p.WithBookmark(bookmarkName);
        }

        Blocks.Add(new WordParagraphBlock(p));
        return this;
    }

    /// <summary>Performs the add paragraph operation.</summary>
    public WordDocumentBuilder AddParagraph(string text)
    {
        var p = new WordParagraphBuilder().SpacingAfterPt(6).LineSpacing(Theme?.Typography.LineSpacing ?? 1.15);
        p.AddText(text);
        Blocks.Add(new WordParagraphBlock(p));
        return this;
    }

    /// <summary>Performs the add paragraph operation.</summary>
    public WordDocumentBuilder AddParagraph(Action<WordParagraphBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var p = new WordParagraphBuilder().SpacingAfterPt(6).LineSpacing(Theme?.Typography.LineSpacing ?? 1.15);
        configure(p);
        Blocks.Add(new WordParagraphBlock(p));
        return this;
    }

    /// <summary>Performs the add bullet list operation.</summary>
    public WordDocumentBuilder AddBulletList(params string[] items) =>
        AddBulletList((IEnumerable<string>)items, 0);

    /// <summary>Performs the add bullet list operation.</summary>
    public WordDocumentBuilder AddBulletList(IEnumerable<string> items, int level = 0)
    {
        ArgumentNullException.ThrowIfNull(items);
        int clamped = Math.Clamp(level, 0, 8);
        foreach (string item in items)
        {
            var p = new WordParagraphBuilder
            {
                NumberingId = 1,
                NumberingLevel = clamped
            };
            p.SpacingAfterPt(3).LineSpacing(Theme?.Typography.LineSpacing ?? 1.15).AddText(item);
            Blocks.Add(new WordParagraphBlock(p));
        }

        return this;
    }

    /// <summary>Performs the add bullet list operation.</summary>
    public WordDocumentBuilder AddBulletList(Action<WordListBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var list = new WordListBuilder();
        configure(list);
        foreach ((string text, int level) in list.Items)
        {
            var p = new WordParagraphBuilder
            {
                NumberingId = 1,
                NumberingLevel = level
            };
            p.SpacingAfterPt(3).LineSpacing(Theme?.Typography.LineSpacing ?? 1.15).AddText(text);
            Blocks.Add(new WordParagraphBlock(p));
        }

        return this;
    }

    /// <summary>新增包含富文字樣式的單一項目符號清單項目。</summary>
    public WordDocumentBuilder AddBulletListItem(Action<WordParagraphBuilder> configure, int level = 0)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var p = new WordParagraphBuilder
        {
            NumberingId = 1,
            NumberingLevel = Math.Clamp(level, 0, 8)
        };
        p.SpacingAfterPt(3).LineSpacing(Theme?.Typography.LineSpacing ?? 1.15);
        configure(p);
        Blocks.Add(new WordParagraphBlock(p));
        return this;
    }

    /// <summary>Performs the add numbered list operation.</summary>
    public WordDocumentBuilder AddNumberedList(params string[] items) =>
        AddNumberedList((IEnumerable<string>)items, 0);

    /// <summary>Performs the add numbered list operation.</summary>
    public WordDocumentBuilder AddNumberedList(IEnumerable<string> items, int level = 0)
    {
        ArgumentNullException.ThrowIfNull(items);
        int clamped = Math.Clamp(level, 0, 8);
        foreach (string item in items)
        {
            var p = new WordParagraphBuilder
            {
                NumberingId = 2,
                NumberingLevel = clamped
            };
            p.SpacingAfterPt(3).LineSpacing(Theme?.Typography.LineSpacing ?? 1.15).AddText(item);
            Blocks.Add(new WordParagraphBlock(p));
        }

        return this;
    }

    /// <summary>Performs the add numbered list operation.</summary>
    public WordDocumentBuilder AddNumberedList(Action<WordListBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var list = new WordListBuilder();
        configure(list);
        foreach ((string text, int level) in list.Items)
        {
            var p = new WordParagraphBuilder
            {
                NumberingId = 2,
                NumberingLevel = level
            };
            p.SpacingAfterPt(3).LineSpacing(Theme?.Typography.LineSpacing ?? 1.15).AddText(text);
            Blocks.Add(new WordParagraphBlock(p));
        }

        return this;
    }

    /// <summary>新增包含富文字樣式的單一編號清單項目。</summary>
    public WordDocumentBuilder AddNumberedListItem(Action<WordParagraphBuilder> configure, int level = 0)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var p = new WordParagraphBuilder
        {
            NumberingId = 2,
            NumberingLevel = Math.Clamp(level, 0, 8)
        };
        p.SpacingAfterPt(3).LineSpacing(Theme?.Typography.LineSpacing ?? 1.15);
        configure(p);
        Blocks.Add(new WordParagraphBlock(p));
        return this;
    }

    /// <summary>Performs the add table operation.</summary>
    public WordDocumentBuilder AddTable(Action<WordTableBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var table = new WordTableBuilder();
        if (Theme is not null)
        {
            table.Style(Theme.Styles.WordTablePreset);
        }
        configure(table);
        Blocks.Add(new WordTableBlock(table));
        return this;
    }

    /// <summary>Performs the add callout operation.</summary>
    public WordDocumentBuilder AddCallout(
        string title,
        string body,
        string? accentHex = null,
        string? fillHex = null)
    {
        string accent = DocumentColor.NormalizeHex(accentHex, Theme?.Colors.Primary ?? DocumentFluentPalette.BrandPrimary);
        string fill = DocumentColor.NormalizeHex(fillHex, Theme?.Colors.PrimaryTint ?? DocumentFluentPalette.BrandPrimaryTint);

        var p = new WordParagraphBuilder()
            .SpacingBeforePt(6)
            .SpacingAfterPt(8)
            .IndentLeftPt(10)
            .LineSpacing(1.2)
            .Shading(fill)
            .LeftBorder(accent, 3.0);

        if (!string.IsNullOrEmpty(title))
        {
            p.AddRun(title, r => r.Bold().Color(accent).FontSize(DefaultFontSizePt));
            if (!string.IsNullOrEmpty(body))
            {
                p.AddLineBreak();
            }
        }

        if (!string.IsNullOrEmpty(body))
        {
            p.AddRun(body, r => r.Color(DefaultTextColorHex).FontSize(DefaultFontSizePt));
        }

        Blocks.Add(new WordParagraphBlock(p));
        return this;
    }

    /// <summary>Performs the add code block operation.</summary>
    public WordDocumentBuilder AddCodeBlock(string code, string? language = null)
    {
        string codeBg = Theme?.Colors.CodeBackground ?? DocumentFluentPalette.SurfaceCode;
        string borderHex = Theme?.Colors.StrokeStrong ?? DocumentFluentPalette.StrokeStrong;
        string monoFont = Theme?.Typography.MonoFont ?? "Consolas";
        string commentColor = Theme?.Colors.TextSecondary ?? DocumentFluentPalette.TextSecondary;
        string textColor = Theme?.Colors.TextPrimary ?? DocumentFluentPalette.TextPrimary;

        var p = new WordParagraphBuilder()
            .SpacingBeforePt(4)
            .SpacingAfterPt(8)
            .IndentLeftPt(8)
            .Shading(codeBg)
            .LeftBorder(borderHex, 2.0);

        if (!string.IsNullOrWhiteSpace(language))
        {
            p.AddRun($"// {language}", r => r.Bold().FontFamily(monoFont, DefaultEastAsiaFont).FontSize(8.5).Color(commentColor));
            p.AddLineBreak();
        }

        string[] lines = (code ?? string.Empty)
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0)
            {
                p.AddLineBreak();
            }

            p.AddRun(lines[i], r => r.FontFamily(monoFont, DefaultEastAsiaFont).FontSize(9.0).Color(textColor));
        }

        Blocks.Add(new WordParagraphBlock(p));
        return this;
    }

    /// <summary>Performs the add horizontal rule operation.</summary>
    public WordDocumentBuilder AddHorizontalRule(string? colorHex = null)
    {
        string color = DocumentColor.NormalizeHex(colorHex, Theme?.Colors.StrokeSubtle ?? DocumentFluentPalette.StrokeSubtle);
        var p = new WordParagraphBuilder()
            .SpacingBeforePt(4)
            .SpacingAfterPt(6)
            .BottomBorder(color, 0.75);
        Blocks.Add(new WordParagraphBlock(p));
        return this;
    }

    /// <summary>Performs the add image operation.</summary>
    public WordDocumentBuilder AddImage(string path, Action<WordImageBuilder>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return AddImage(File.ReadAllBytes(path), configure);
    }

    /// <summary>Performs the add image operation.</summary>
    public WordDocumentBuilder AddImage(byte[] bytes, Action<WordImageBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        OoxmlImageInfo info = OoxmlImageHelper.Inspect(bytes);
        var options = new WordImageBuilder();
        configure?.Invoke(options);
        Blocks.Add(new WordImageBlock(bytes, info, options));
        return this;
    }

    /// <summary>Performs the add page break operation.</summary>
    public WordDocumentBuilder AddPageBreak()
    {
        Blocks.Add(new WordPageBreakBlock());
        return this;
    }

    /// <summary>Appends a mathematical equation (<c>&lt;m:oMathPara&gt;</c> or inline <c>&lt;m:oMath&gt;</c>) parsed from LaTeX.</summary>
    public WordDocumentBuilder AddEquation(string latex, Action<MathEquationOptionsBuilder>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(latex);
        var builder = new MathEquationOptionsBuilder();
        if (Theme is not null) builder.Color(Theme.Colors.TextPrimary);
        configure?.Invoke(builder);
        Blocks.Add(new WordEquationBlock(latex.Trim(), builder.Build()));
        return this;
    }

    /// <summary>Performs the to bytes operation.</summary>
    public byte[] ToBytes() => WordXmlWriter.BuildPackage(this);

    /// <summary>Performs the save operation.</summary>
    public void Save(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);

        string ext = Path.GetExtension(path);
        if (string.Equals(ext, ".dotx", StringComparison.OrdinalIgnoreCase))
        {
            SaveAsTemplate(path);
            return;
        }

        if (string.Equals(ext, ".xml", StringComparison.OrdinalIgnoreCase))
        {
            SaveAsFlatOpcXml(path);
            return;
        }

        string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        using FileStream fs = File.Create(path);
        Save(fs);
    }

    /// <summary>Performs the save operation.</summary>
    public void Save(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        byte[] bytes = ToBytes();
        stream.Write(bytes, 0, bytes.Length);
    }

    internal static WordParagraphBuilder BuildStandardFooterParagraph(
        string text,
        TextAlignment align,
        bool includePageNumbers,
        OoxmlTheme? theme)
    {
        string textColor = theme?.Colors.TextSecondary ?? DocumentFluentPalette.TextSecondary;
        string mutedColor = theme?.Colors.TextMuted ?? DocumentFluentPalette.TextMuted;
        var p = new WordParagraphBuilder().Align(align);
        AppendHeaderFooterTokens(p, text, 9.0, textColor);
        if (includePageNumbers && !text.Contains("{PAGE}", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrEmpty(text))
            {
                p.AddRun("  |  ", r => r.FontSize(9.0).Color(mutedColor));
            }

            p.AddPageNumberField(r => r.FontSize(9.0).Color(textColor));
            p.AddRun(" / ", r => r.FontSize(9.0).Color(mutedColor));
            p.AddTotalPagesField(r => r.FontSize(9.0).Color(textColor));
        }

        return p;
    }

    internal static void AppendHeaderFooterTokens(WordParagraphBuilder p, string text, double fontSizePt, string colorHex)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        int pos = 0;
        while (pos < text.Length)
        {
            int nextPage = text.IndexOf("{PAGE}", pos, StringComparison.OrdinalIgnoreCase);
            int nextNum = text.IndexOf("{NUMPAGES}", pos, StringComparison.OrdinalIgnoreCase);
            int nextToken = -1;
            bool isPage = false;

            if (nextPage >= 0 && (nextNum < 0 || nextPage <= nextNum))
            {
                nextToken = nextPage;
                isPage = true;
            }
            else if (nextNum >= 0)
            {
                nextToken = nextNum;
                isPage = false;
            }

            if (nextToken < 0)
            {
                p.AddRun(text[pos..], r => r.FontSize(fontSizePt).Color(colorHex));
                break;
            }

            if (nextToken > pos)
            {
                p.AddRun(text[pos..nextToken], r => r.FontSize(fontSizePt).Color(colorHex));
            }

            if (isPage)
            {
                p.AddPageNumberField(r => r.FontSize(fontSizePt).Color(colorHex));
                pos = nextToken + "{PAGE}".Length;
            }
            else
            {
                p.AddTotalPagesField(r => r.FontSize(fontSizePt).Color(colorHex));
                pos = nextToken + "{NUMPAGES}".Length;
            }
        }
    }
}
