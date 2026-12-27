using System.Globalization;
using System.Text;

namespace Morion.Document.Pdf.Fonts;

/// <summary>
/// 複雜書寫系統（希伯來語、泰語、天城文）字形簇與視覺重排整形器。
/// 負責保護 RTL 組合附標簇、處理泰語聲調堆疊判斷，以及執行天城文短母音前置與 Reph 後移。
/// </summary>
internal static class PdfComplexScriptShaper
{
    private const int DevanagariVirama = 0x094D;
    private const int DevanagariRa = 0x0930;
    private const int DevanagariShortIMatra = 0x093F;
    private const int DevanagariNukta = 0x093C;

    /// <summary>
    /// 判斷字碼點是否為不應獨立折行或被 RTL 反轉拆散的組合附標。
    /// </summary>
    internal static bool IsCombiningClusterMark(int cp)
    {
        if (IsThaiCombiningMark(cp) || IsDevanagariClusterTail(cp) || IsHebrewDiacritic(cp))
            return true;

        UnicodeCategory cat = CharUnicodeInfo.GetUnicodeCategory(cp);
        return cat is UnicodeCategory.NonSpacingMark
            or UnicodeCategory.SpacingCombiningMark
            or UnicodeCategory.EnclosingMark;
    }

    /// <summary>
    /// 判斷字碼點是否為希伯來語音符（Niqqud）或吟誦符號（Cantillation）。
    /// </summary>
    internal static bool IsHebrewDiacritic(int cp) => cp is >= 0x0591 and <= 0x05C7;

    /// <summary>
    /// 判斷字碼點是否為泰語上位母音（Sara I / II / Ue / Uee / Mai Han-Akat / Tai Khoo）。
    /// </summary>
    internal static bool IsThaiAboveVowel(int cp) =>
        cp is 0x0E31 or 0x0E34 or 0x0E35 or 0x0E36 or 0x0E37 or 0x0E47;

    /// <summary>
    /// 判斷字碼點是否為泰語聲調符號或上位附標（Mai Ek / Tho / Tri / Chattawa / Thanthakhat 等）。
    /// </summary>
    internal static bool IsThaiToneMark(int cp) =>
        cp is >= 0x0E48 and <= 0x0E4E;

    /// <summary>
    /// 判斷字碼點是否為泰語組合母音或聲調附標（含上下位母音與聲調）。
    /// </summary>
    internal static bool IsThaiCombiningMark(int cp) =>
        cp is 0x0E31 or (>= 0x0E34 and <= 0x0E3A) or (>= 0x0E47 and <= 0x0E4E);

    /// <summary>
    /// 將 RTL 邏輯字碼點序列反轉為視覺順序，同時將基字元與其後附組合標記保留為不可分割的字形簇。
    /// 每個簇內維持 [基字元, 附標1, 附標2, ...]，確保 GPOS Mark-to-Base / Mark-to-Mark 正常運作。
    /// </summary>
    internal static void ReverseRtlPreservingClusters(
        IReadOnlyList<int> cps,
        Func<int, int> mapMirrored,
        StringBuilder destination)
    {
        if (cps.Count == 0)
            return;

        // 先切分為 [基字元 + 所有後續組合標記] 的字形簇
        var clusters = new List<(int Start, int Length)>(cps.Count);
        int i = 0;
        while (i < cps.Count)
        {
            int start = i++;
            while (i < cps.Count && IsCombiningClusterMark(cps[i]))
                i++;
            clusters.Add((start, i - start));
        }

        // 以簇為單位進行 RTL 反轉；簇內部維持邏輯順序（基字在前、附標在後）
        for (int c = clusters.Count - 1; c >= 0; c--)
        {
            (int start, int length) = clusters[c];
            int baseCp = mapMirrored(cps[start]);
            destination.Append(char.ConvertFromUtf32(baseCp));
            for (int k = 1; k < length; k++)
                destination.Append(char.ConvertFromUtf32(cps[start + k]));
        }
    }

    /// <summary>
    /// 對泰語文本進行規範化整形（將異常的 [聲調 + 上位母音] 順序正規化為 [上位母音 + 聲調]，並合成 Sara Am 分解邏輯）。
    /// </summary>
    internal static string ShapeThai(string text, Func<int, bool>? canEncode = null)
    {
        if (string.IsNullOrEmpty(text))
            return text;

        bool hasThai = false;
        foreach (Rune r in text.EnumerateRunes())
        {
            if (r.Value is >= 0x0E00 and <= 0x0E7F)
            {
                hasThai = true;
                break;
            }
        }

        if (!hasThai)
            return text;

        var runes = new List<int>(text.Length + 4);
        foreach (Rune r in text.EnumerateRunes())
            runes.Add(r.Value);

        // 若出現非正規序列（聲調在前、上位母音在後），正規化為先上位母音再聲調，利於堆疊與 OpenType mkmk
        for (int i = 0; i + 1 < runes.Count; i++)
        {
            if (IsThaiToneMark(runes[i]) && IsThaiAboveVowel(runes[i + 1]))
            {
                (runes[i], runes[i + 1]) = (runes[i + 1], runes[i]);
            }
        }

        // Sara Am (U+0E33) 分解為 Nikhahit (U+0E4D) + Sara Aa (U+0E32)：
        // 1) 若前方為聲調符號 [Tone, U+0E33]，重排為 [U+0E4D, Tone, U+0E32] 使聲調正確疊加於 Nikhahit 上方；
        // 2) 若字型缺 U+0E33 但具備 U+0E4D + U+0E32，分解以確保正確渲染。
        bool canDecomposeSaraAm = canEncode is null || (canEncode(0x0E4D) && canEncode(0x0E32));
        if (canDecomposeSaraAm)
        {
            for (int i = 0; i < runes.Count; i++)
            {
                if (runes[i] != 0x0E33) continue;
                if (i > 0 && IsThaiToneMark(runes[i - 1]))
                {
                    int tone = runes[i - 1];
                    runes[i - 1] = 0x0E4D;
                    runes[i] = tone;
                    runes.Insert(i + 1, 0x0E32);
                    i++;
                }
                else if (canEncode is not null && !canEncode(0x0E33))
                {
                    runes[i] = 0x0E4D;
                    runes.Insert(i + 1, 0x0E32);
                    i++;
                }
            }
        }

        var sb = new StringBuilder(runes.Count);
        foreach (int cp in runes)
            sb.Append(char.ConvertFromUtf32(cp));

        return sb.ToString();
    }

    /// <summary>
    /// 對天城文（Devanagari）文本執行基本音節重排：
    /// 1) 將 <c>U+093F</c>（i-matra）前移至所屬輔音（或半輔音合字）音節起始之前；
    /// 2) 將音節開頭之 Reph（<c>U+0930 + U+094D</c>）後移至核心輔音及其母音符號之後。
    /// </summary>
    internal static string ShapeDevanagari(string text)
    {
        if (string.IsNullOrEmpty(text))
            return text;

        bool hasDevanagari = false;
        foreach (Rune r in text.EnumerateRunes())
        {
            if (r.Value is >= 0x0900 and <= 0x097F)
            {
                hasDevanagari = true;
                break;
            }
        }

        if (!hasDevanagari)
            return text;

        var runes = new List<int>(text.Length);
        foreach (Rune r in text.EnumerateRunes())
            runes.Add(r.Value);

        var sb = new StringBuilder(runes.Count);
        int i = 0;
        while (i < runes.Count)
        {
            int cp = runes[i];
            if (!IsDevanagariConsonant(cp))
            {
                sb.Append(char.ConvertFromUtf32(cp));
                i++;
                continue;
            }

            // 收集一個完整音節：[C (Nukta?) (Virama C (Nukta?))*] [Matras / Modifiers]
            int sylStart = i;
            i = AdvancePastConsonantCore(runes, i);
            while (i < runes.Count && IsDevanagariPostCoreMark(runes[i]))
                i++;

            EmitReorderedDevanagariSyllable(runes, sylStart, i, sb);
        }

        return sb.ToString();
    }

    private static int AdvancePastConsonantCore(List<int> runes, int start)
    {
        int idx = start + 1;
        if (idx < runes.Count && runes[idx] == DevanagariNukta)
            idx++;

        while (idx + 1 < runes.Count && runes[idx] == DevanagariVirama && IsDevanagariConsonant(runes[idx + 1]))
        {
            idx += 2; // Virama + next Consonant
            if (idx < runes.Count && runes[idx] == DevanagariNukta)
                idx++;
        }

        // 若核心以顯式 Virama 結尾（無後續輔音），亦納入核心
        if (idx < runes.Count && runes[idx] == DevanagariVirama)
            idx++;

        return idx;
    }

    private static void EmitReorderedDevanagariSyllable(List<int> runes, int start, int end, StringBuilder sb)
    {
        int cursor = start;
        bool hasReph = end - start >= 3
            && runes[start] == DevanagariRa
            && runes[start + 1] == DevanagariVirama
            && IsDevanagariConsonant(runes[start + 2]);

        if (hasReph)
            cursor += 2;

        // 檢查音節內是否帶有 U+093F (i-matra)
        int iMatraIndex = -1;
        for (int k = cursor; k < end; k++)
        {
            if (runes[k] == DevanagariShortIMatra)
            {
                iMatraIndex = k;
                break;
            }
        }

        if (iMatraIndex >= 0)
            sb.Append(char.ConvertFromUtf32(DevanagariShortIMatra));

        // 輸出核心與除 i-matra 以外的附標，並在尾部附掛 Reph（若有）
        bool insertedReph = false;
        for (int k = cursor; k < end; k++)
        {
            if (k == iMatraIndex)
                continue;

            int cp = runes[k];
            if (hasReph && !insertedReph && cp is 0x0901 or 0x0902 or 0x0903)
            {
                // Reph 位於鼻音符號（Candrabindu / Anusvara / Visarga）之前，依 Unicode 標準視覺順序
                sb.Append(char.ConvertFromUtf32(DevanagariRa));
                sb.Append(char.ConvertFromUtf32(DevanagariVirama));
                insertedReph = true;
            }

            sb.Append(char.ConvertFromUtf32(cp));
        }

        if (hasReph && !insertedReph)
        {
            sb.Append(char.ConvertFromUtf32(DevanagariRa));
            sb.Append(char.ConvertFromUtf32(DevanagariVirama));
        }
    }

    private static bool IsDevanagariConsonant(int cp) =>
        cp is (>= 0x0915 and <= 0x0939) or (>= 0x0958 and <= 0x095F) or 0x0979 or 0x097A;

    private static bool IsDevanagariPostCoreMark(int cp) =>
        cp is (>= 0x0900 and <= 0x0903)
           or 0x093A or 0x093B
           or (>= 0x093E and <= 0x094C)
           or 0x094E or 0x094F
           or (>= 0x0951 and <= 0x0957)
           or 0x0962 or 0x0963;

    private static bool IsDevanagariClusterTail(int cp) =>
        cp is 0x093C or 0x094D || IsDevanagariPostCoreMark(cp);
}
