using Morion.Document.Markdown.Core.Contracts;
using Morion.Document.Markdown.Core.Parsing;
using Morion.Document.Markdown.Core.Rendering;
using Morion.Document.Markdown.Core.Syntax;

namespace Morion.Document.Markdown.Core;

/// <summary>
/// 不可變之 Markdown 解析與安全 HTML 算繪管線實例，封裝 <see cref="MarkdownParseOptions"/> 與 <see cref="MarkdownHtmlRenderOptions"/>。
/// </summary>
public sealed class MorionMarkdownPipeline
{
    /// <summary>標準預設管線（啟用完整 CommonMark、GFM、GitHub Alerts、YAML Front Matter 與 Mermaid 圖表 SVG 算繪）。</summary>
    public static MorionMarkdownPipeline Default { get; } = new(
        MarkdownParseOptions.Default,
        MarkdownHtmlRenderOptions.Default);

    /// <summary>嚴格 CommonMark 預設管線（停用 GFM 與擴充語法，維持預設 XSS 安全算繪防護）。</summary>
    public static MorionMarkdownPipeline CommonMarkStrict { get; } = new(
        MarkdownParseOptions.CommonMarkStrict,
        MarkdownHtmlRenderOptions.Default);

    /// <summary>
    /// 初始化不可變之 <see cref="MorionMarkdownPipeline"/> 實例，並立即驗證組態語義契約。
    /// </summary>
    /// <param name="parseOptions">解析組態契約；未指定時採用 <see cref="MarkdownParseOptions.Default"/>。</param>
    /// <param name="htmlRenderOptions">HTML 算繪組態契約；未指定時採用 <see cref="MarkdownHtmlRenderOptions.Default"/>。</param>
    /// <exception cref="ArgumentException">當任一組態未通過 <c>IsValidSemanticContract</c> 驗證時擲出。</exception>
    public MorionMarkdownPipeline(
        MarkdownParseOptions? parseOptions = null,
        MarkdownHtmlRenderOptions? htmlRenderOptions = null)
    {
        ParseOptions = parseOptions ?? MarkdownParseOptions.Default;
        if (!ParseOptions.IsValidSemanticContract(out string? parseViolation))
        {
            throw new ArgumentException(parseViolation, nameof(parseOptions));
        }

        HtmlRenderOptions = htmlRenderOptions ?? MarkdownHtmlRenderOptions.Default;
        if (!HtmlRenderOptions.IsValidSemanticContract(out string? renderViolation))
        {
            throw new ArgumentException(renderViolation, nameof(htmlRenderOptions));
        }
    }

    /// <summary>此管線套用之 Markdown 解析組態契約。</summary>
    public MarkdownParseOptions ParseOptions { get; }

    /// <summary>此管線套用之 HTML 安全算繪組態契約。</summary>
    public MarkdownHtmlRenderOptions HtmlRenderOptions { get; }

    /// <summary>使用本管線組態解析 Markdown 原始文字為 <see cref="MarkdownDocument"/>。</summary>
    /// <param name="markdown">輸入之 Markdown 原始字串。</param>
    /// <returns>解析完成之 <see cref="MarkdownDocument"/>。</returns>
    public MarkdownDocument Parse(string? markdown) =>
        MarkdownBlockParser.Parse(markdown, ParseOptions);

    /// <summary>使用本管線之 <see cref="HtmlRenderOptions"/> 將 <see cref="MarkdownDocument"/> 算繪為 HTML5 字串。</summary>
    /// <param name="document">已解析之 Markdown AST 文件。</param>
    /// <returns>安全算繪完成之 HTML5 字串。</returns>
    public string RenderHtml(MarkdownDocument document) =>
        MarkdownHtmlRenderer.RenderHtml(document, HtmlRenderOptions);

    /// <summary>使用本管線組態將 Markdown 原始文字解析並算繪為 HTML5 字串。</summary>
    /// <param name="markdown">輸入之 Markdown 原始字串。</param>
    /// <returns>安全算繪完成之 HTML5 字串。</returns>
    public string ToHtml(string? markdown)
    {
        MarkdownDocument document = Parse(markdown);
        return RenderHtml(document);
    }

    /// <summary>使用本管線之 <see cref="HtmlRenderOptions"/> 將 <see cref="MarkdownDocument"/> 算繪為 HTML5 字串。</summary>
    /// <param name="document">已解析之 Markdown AST 文件。</param>
    /// <returns>安全算繪完成之 HTML5 字串。</returns>
    public string ToHtml(MarkdownDocument document) =>
        RenderHtml(document);

    /// <summary>使用本管線之 <see cref="ParseOptions"/> 將 Markdown 原始文字擷取為純文字。</summary>
    /// <param name="markdown">輸入之 Markdown 原始字串。</param>
    /// <returns>純文字內容字串。</returns>
    public string ToPlainText(string? markdown)
    {
        MarkdownDocument document = Parse(markdown);
        return MarkdownHtmlRenderer.ToPlainText(document);
    }

    /// <summary>從已解析之 <see cref="MarkdownDocument"/> 擷取可讀純文字內容。</summary>
    /// <param name="document">已解析之 Markdown AST 文件。</param>
    /// <returns>純文字內容字串。</returns>
    public string ToPlainText(MarkdownDocument document) =>
        MarkdownHtmlRenderer.ToPlainText(document);
}
