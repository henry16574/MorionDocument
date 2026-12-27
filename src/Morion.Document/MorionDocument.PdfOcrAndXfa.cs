using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Ocr;
using Morion.Document.Pdf.Xfa;

namespace Morion.Document;

public static partial class MorionDocument
{
    /// <summary>透過可插拔的 <see cref="IPdfOcrEngine"/> 針對掃描頁或無文字頁執行 OCR，並嵌入隱形可搜尋文字圖層。</summary>
    public static Task<byte[]> MakePdfSearchableAsync(
        byte[] pdfBytes, IPdfOcrEngine ocrEngine, PdfOcrSearchableOptions? options = null, CancellationToken ct = default) =>
        MorionPdf.MakeSearchableAsync(pdfBytes, ocrEngine, options, ct);

    /// <summary>執行 OCR 隱形文字圖層疊加後非同步寫入目標 PDF 檔案路徑。</summary>
    public static Task MakePdfSearchableToFileAsync(
        byte[] pdfBytes, string outputPath, IPdfOcrEngine ocrEngine, PdfOcrSearchableOptions? options = null, CancellationToken ct = default) =>
        MorionPdf.MakeSearchableToFileAsync(pdfBytes, outputPath, ocrEngine, options, ct);

    /// <summary>混合擷取 PDF 文字內容：原生文字頁直接擷取，掃描頁自動呼叫 <see cref="IPdfOcrEngine"/> 辨識。</summary>
    public static Task<PdfOcrTextExtractionResult> ExtractPdfTextWithOcrAsync(
        byte[] pdfBytes, IPdfOcrEngine ocrEngine, PdfOcrSearchableOptions? options = null, CancellationToken ct = default) =>
        MorionPdf.ExtractTextWithOcrAsync(pdfBytes, ocrEngine, options, ct);

    /// <summary>檢視 PDF 是否內嵌 Adobe XFA 表單，並以 XXE 安全防護方式解析封包與欄位值。</summary>
    public static PdfXfaDocumentInfo InspectPdfXfa(byte[] pdfBytes) =>
        MorionPdf.InspectXfa(pdfBytes);

    /// <inheritdoc cref="InspectPdfXfa(byte[])"/>
    public static Task<PdfXfaDocumentInfo> InspectPdfXfaAsync(byte[] pdfBytes, CancellationToken ct = default) =>
        MorionPdf.InspectXfaAsync(pdfBytes, ct);

    /// <summary>以 XXE 安全防護方式更新 XFA <c>datasets</c> XML 資料集欄位值。</summary>
    public static byte[] FillPdfXfaData(byte[] pdfBytes, IReadOnlyDictionary<string, string> fieldValues) =>
        MorionPdf.FillXfa(pdfBytes, fieldValues);

    /// <inheritdoc cref="FillPdfXfaData(byte[], IReadOnlyDictionary{string, string})"/>
    public static Task<byte[]> FillPdfXfaDataAsync(byte[] pdfBytes, IReadOnlyDictionary<string, string> fieldValues, CancellationToken ct = default) =>
        MorionPdf.FillXfaAsync(pdfBytes, fieldValues, ct);

    /// <summary>將互動式 XFA 表單平面化渲染為純靜態、無 XFA/AcroForm 依存之可搜尋 PDF。</summary>
    public static byte[] FlattenPdfXfaToStaticPdf(byte[] pdfBytes, PdfXfaFlattenOptions? options = null) =>
        MorionPdf.FlattenXfa(pdfBytes, options);

    /// <inheritdoc cref="FlattenPdfXfaToStaticPdf(byte[], PdfXfaFlattenOptions?)"/>
    public static Task<byte[]> FlattenPdfXfaToStaticPdfAsync(byte[] pdfBytes, PdfXfaFlattenOptions? options = null, CancellationToken ct = default) =>
        MorionPdf.FlattenXfaAsync(pdfBytes, options, ct);
}
