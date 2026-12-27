namespace Morion.Document.Markdown.Core.ColorCodes;

/// <summary>
/// 識別後之色碼格式種類。
/// </summary>
public enum ColorCodeFormat
{
    /// <summary>3 位十六進位色碼 (<c>#RGB</c>)。</summary>
    Hex3,

    /// <summary>6 位十六進位色碼 (<c>#RRGGBB</c>)。</summary>
    Hex6,

    /// <summary>8 位十六進位色碼 (<c>#AARRGGBB</c>，採用標準 WinUI／XAML／.NET ARGB 位元組順序)。</summary>
    Hex8Argb,

    /// <summary>不透明 RGB 函式色碼 (<c>rgb(r, g, b)</c> 或 <c>rgb(r g b)</c>)。</summary>
    Rgb,

    /// <summary>含透明度 RGBA 函式色碼 (<c>rgba(r, g, b, a)</c> 或 <c>rgb(r g b / a)</c>)。</summary>
    Rgba,

    /// <summary>不透明 HSL 函式色碼 (<c>hsl(h, s%, l%)</c> 或 <c>hsl(h s% l%)</c>)。</summary>
    Hsl,

    /// <summary>含透明度 HSLA 函式色碼 (<c>hsla(h, s%, l%, a)</c> 或 <c>hsl(h s% l% / a)</c>)。</summary>
    Hsla
}
