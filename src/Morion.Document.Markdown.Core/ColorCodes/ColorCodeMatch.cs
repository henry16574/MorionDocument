using System.Globalization;

namespace Morion.Document.Markdown.Core.ColorCodes;

/// <summary>
/// 單筆成功解析之行內色碼結構化結果。
/// </summary>
/// <param name="Start">色碼於原始輸入字串中之起始字元索引。</param>
/// <param name="Length">色碼於原始輸入字串中之字元長度。</param>
/// <param name="RawText">保留原始大小寫與格式之色碼字串。</param>
/// <param name="A">透明度通道 (0–255)。</param>
/// <param name="R">紅色通道 (0–255)。</param>
/// <param name="G">綠色通道 (0–255)。</param>
/// <param name="B">藍色通道 (0–255)。</param>
/// <param name="Format">解析識別之色碼語法格式。</param>
public readonly record struct ColorCodeMatch(
    int Start,
    int Length,
    string RawText,
    byte A,
    byte R,
    byte G,
    byte B,
    ColorCodeFormat Format)
{
    /// <summary>轉換為標準大寫十六進位色碼（不透明輸出 <c>#RRGGBB</c>，含透明度輸出 XAML 標準 <c>#AARRGGBB</c>）。</summary>
    public string ToStandardHex() =>
        A == byte.MaxValue
            ? $"#{R:X2}{G:X2}{B:X2}"
            : $"#{A:X2}{R:X2}{G:X2}{B:X2}";

    /// <summary>轉換為瀏覽器 CSS 可安全套用之 <c>rgb(...)</c> 或 <c>rgba(...)</c> 字串。</summary>
    public string ToCssColorString()
    {
        if (A == byte.MaxValue)
        {
            return string.Create(CultureInfo.InvariantCulture, $"rgb({R}, {G}, {B})");
        }

        double alpha = Math.Round(A / 255.0, 3, MidpointRounding.AwayFromZero);
        return string.Create(CultureInfo.InvariantCulture, $"rgba({R}, {G}, {B}, {alpha:0.###})");
    }

    /// <summary>驗證色碼匹配結果之語意契約不變量。</summary>
    public bool IsValidSemanticContract(out string? violation)
    {
        if (Start < 0 || Length <= 0 || string.IsNullOrEmpty(RawText))
        {
            violation = "COLOR_MATCH_INVALID_SPAN";
            return false;
        }

        if (!Enum.IsDefined(Format))
        {
            violation = "COLOR_MATCH_UNKNOWN_FORMAT";
            return false;
        }

        violation = null;
        return true;
    }
}
