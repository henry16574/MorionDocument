using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Morion.Document.Pdf;

namespace Morion.Document.Pdf.Ocr;

/// <summary>
/// 可插拔 OCR 辨識引擎介面。外部可接入 Tesseract、Azure AI Document Intelligence、PaddleOCR 或本機推論模型，
/// 使 <c>Morion.Document</c> 在維持零外部 NuGet 相依性的同時產出可搜尋之雙層 PDF。
/// </summary>
public interface IPdfOcrEngine
{
    /// <summary>
    /// 針對單一 PDF 頁面輸入影像進行 OCR 文字辨識，並回傳標準化左上角座標文字塊。
    /// </summary>
    Task<PdfOcrPageResult> RecognizePageAsync(PdfOcrPageInput pageInput, CancellationToken ct = default);
}

/// <summary>
/// 單一 PDF 頁面中擷取出的影像資訊與位元組負載，供 <see cref="IPdfOcrEngine"/> 進行辨識。
/// </summary>
public sealed record PdfOcrImageInput(
    byte[] ImageBytes,
    string FormatHint,
    int WidthPx,
    int HeightPx,
    PdfRect BoundingBoxPt);

/// <summary>
/// 傳入 <see cref="IPdfOcrEngine"/> 的單頁 OCR 辨識上下文。
/// </summary>
public sealed record PdfOcrPageInput(
    int PageNumber,
    double PageWidthPt,
    double PageHeightPt,
    string ExistingText,
    IReadOnlyList<PdfOcrImageInput> Images,
    string LanguageHint = "eng",
    int PageRotationDegrees = 0);

/// <summary>
/// 單一 OCR 辨識字詞結果。座標採用相對於頁面左上角的標準化範圍 <c>[0, 1]</c>。
/// </summary>
public sealed record PdfOcrWord(
    string Text,
    double NormalizedX,
    double NormalizedY,
    double NormalizedWidth,
    double NormalizedHeight,
    double Confidence = 1.0);

/// <summary>
/// 單一頁面的 OCR 辨識結果集合。
/// </summary>
public sealed record PdfOcrPageResult(
    int PageNumber,
    IReadOnlyList<PdfOcrWord> Words);

/// <summary>
/// 可搜尋 PDF（隱形文字圖層 <c>3 Tr</c>）寫入與 OCR 文字擷取設定選項。
/// </summary>
public sealed class PdfOcrSearchableOptions
{
    /// <summary>是否跳過已含有可選取文字內容的頁面。預設為 <see langword="true"/>。</summary>
    public bool SkipPagesWithExistingText { get; set; } = true;

    /// <summary>最低接受信心分數（低於此門檻的字詞將被忽略）。預設為 <c>0.0</c>。</summary>
    public double MinimumConfidence { get; set; }

    /// <summary>給定 OCR 引擎的語言提示代碼（如 <c>"eng"</c>、<c>"chi_tra+eng"</c>）。預設為 <c>"eng"</c>。</summary>
    public string LanguageHint { get; set; } = "eng";

    /// <summary>選用：嵌入隱形文字圖層時優先使用的 TrueType 字型檔路徑。</summary>
    public string? CustomFontPath { get; set; }

    /// <summary>選用：嵌入隱形文字圖層時優先使用的 TrueType 字型位元組。</summary>
    public byte[]? CustomFontBytes { get; set; }

    /// <summary>當原始 PDF 結構允許時，是否使用增量更新（Incremental Update）寫入文字層。預設為 <see langword="true"/>。</summary>
    public bool UseIncrementalUpdate { get; set; } = true;

    /// <summary>選用：僅處理指定之 1-based 頁碼清單；若為 <see langword="null"/> 則處理全部頁面。</summary>
    public IReadOnlyList<int>? PageNumbers { get; set; }
}

/// <summary>
/// 結合原生 PDF 文字擷取與 <see cref="IPdfOcrEngine"/> 的單頁文字擷取結果。
/// </summary>
public sealed record PdfOcrPageText(
    int PageNumber,
    string Text,
    bool UsedOcr);

/// <summary>
/// 結合原生 PDF 文字與 OCR fallback 的全文件文字擷取結果。
/// </summary>
public sealed record PdfOcrTextExtractionResult(
    string FullText,
    IReadOnlyList<PdfOcrPageText> Pages);
