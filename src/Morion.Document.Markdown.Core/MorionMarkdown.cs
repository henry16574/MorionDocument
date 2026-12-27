using Morion.Document.Markdown.Core.Contracts;
using Morion.Document.Markdown.Core.Parsing;
using Morion.Document.Markdown.Core.Rendering;
using Morion.Document.Markdown.Core.Syntax;

namespace Morion.Document.Markdown.Core;

/// <summary>
/// <c>Morion.Document.Markdown.Core</c> 公開靜態入口類別，提供零外部相依、NativeAOT 相容之 Markdown 解析、HTML5 安全算繪與純文字擷取 API。
/// </summary>
public static class MorionMarkdown
{
    /// <summary>
    /// 將 Markdown 原始字串解析為結構化 <see cref="MarkdownDocument"/> 抽象語法樹。
    /// </summary>
    /// <param name="markdown">輸入之 Markdown 原始字串。</param>
    /// <param name="options">解析組態契約；未指定時採用 <see cref="MarkdownParseOptions.Default"/>。</param>
    /// <returns>解析完成之 <see cref="MarkdownDocument"/>。</returns>
    public static MarkdownDocument Parse(string? markdown, MarkdownParseOptions? options = null) =>
        MarkdownBlockParser.Parse(markdown, options);

    /// <summary>
    /// 將 Markdown 原始字串解析並算繪為具備 XSS 防護之 HTML5 字串。
    /// </summary>
    /// <param name="markdown">輸入之 Markdown 原始字串。</param>
    /// <param name="parseOptions">解析組態契約；未指定時採用 <see cref="MarkdownParseOptions.Default"/>。</param>
    /// <param name="renderOptions">HTML 算繪組態契約；未指定時採用 <see cref="MarkdownHtmlRenderOptions.Default"/>。</param>
    /// <returns>安全算繪完成之 HTML5 字串。</returns>
    public static string ToHtml(
        string? markdown,
        MarkdownParseOptions? parseOptions = null,
        MarkdownHtmlRenderOptions? renderOptions = null)
    {
        MarkdownDocument document = MarkdownBlockParser.Parse(markdown, parseOptions);
        return MarkdownHtmlRenderer.RenderHtml(document, renderOptions);
    }

    /// <summary>
    /// 將已解析之 <see cref="MarkdownDocument"/> 算繪為具備 XSS 防護之 HTML5 字串。
    /// </summary>
    /// <param name="document">已解析之 Markdown AST 文件。</param>
    /// <param name="renderOptions">HTML 算繪組態契約；未指定時採用 <see cref="MarkdownHtmlRenderOptions.Default"/>。</param>
    /// <returns>安全算繪完成之 HTML5 字串。</returns>
    public static string ToHtml(MarkdownDocument document, MarkdownHtmlRenderOptions? renderOptions = null) =>
        MarkdownHtmlRenderer.RenderHtml(document, renderOptions);

    /// <summary>
    /// 將 Markdown 原始字串解析並擷取為可讀純文字內容。
    /// </summary>
    /// <param name="markdown">輸入之 Markdown 原始字串。</param>
    /// <param name="parseOptions">解析組態契約；未指定時採用 <see cref="MarkdownParseOptions.Default"/>。</param>
    /// <returns>擷取後之純文字字串。</returns>
    public static string ToPlainText(string? markdown, MarkdownParseOptions? parseOptions = null)
    {
        MarkdownDocument document = MarkdownBlockParser.Parse(markdown, parseOptions);
        return MarkdownHtmlRenderer.ToPlainText(document);
    }

    /// <summary>
    /// 從已解析之 <see cref="MarkdownDocument"/> 擷取可讀純文字內容。
    /// </summary>
    /// <param name="document">已解析之 Markdown AST 文件。</param>
    /// <returns>擷取後之純文字字串。</returns>
    public static string ToPlainText(MarkdownDocument document) =>
        MarkdownHtmlRenderer.ToPlainText(document);
}
