using System.Collections.Generic;
using Morion.Document.Pdf.Layout;

namespace Morion.Document.Pdf.Xfa;

/// <summary>
/// PDF 表單內嵌 Adobe XFA 架構型態分類。
/// </summary>
public enum PdfXfaFormType
{
    /// <summary>文件不含 XFA 表單資料。</summary>
    None = 0,
    /// <summary>靜態 XFA 表單（固定頁面配置，常搭配 AcroForm 同步呈現）。</summary>
    Static = 1,
    /// <summary>動態 XFA 表單（依資料量動態延展子表單或設定 <c>/NeedsRendering true</c>）。</summary>
    Dynamic = 2
}

/// <summary>
/// 單一 XFA XML 資料封包（例如 <c>template</c>、<c>datasets</c>、<c>config</c>）。
/// </summary>
public sealed record PdfXfaPacketInfo(
    string Name,
    string XmlContent);

/// <summary>
/// 從 XFA <c>template</c> 與 <c>datasets</c> 合併解析出的表單欄位資訊。
/// </summary>
public sealed record PdfXfaFieldInfo(
    string Name,
    string Path,
    string? Value,
    string FieldType,
    double? XPt,
    double? YPt,
    double? WidthPt,
    double? HeightPt);

/// <summary>
/// XFA 文件檢視結果，包含表單型態、所有 XML 封包與解析欄位列表。
/// </summary>
public sealed record PdfXfaDocumentInfo(
    bool HasXfa,
    PdfXfaFormType FormType,
    IReadOnlyList<PdfXfaPacketInfo> Packets,
    IReadOnlyList<PdfXfaFieldInfo> Fields);

/// <summary>
/// 將互動式 XFA 表單平面化轉換為靜態可搜尋 PDF 的版面選項。
/// </summary>
public sealed class PdfXfaFlattenOptions
{
    /// <summary>靜態輸出頁面尺寸。若為 <see langword="null"/> 則預設使用 A4 直向。</summary>
    public PdfPageSize? PageSize { get; set; }

    /// <summary>靜態輸出頁面邊界。若為 <see langword="null"/> 則使用預設邊界。</summary>
    public PdfMargins? Margins { get; set; }

    /// <summary>欄位標籤與數值字級（點數 pt）。預設為 <c>10.0</c>。</summary>
    public double FontSizePt { get; set; } = 10.0;

    /// <summary>是否一併輸出欄位名稱標籤。預設為 <see langword="true"/>。</summary>
    public bool IncludeFieldLabels { get; set; } = true;

    /// <summary>靜態輸出 PDF 的文件標題中繼資料。</summary>
    public string? DocumentTitle { get; set; }
}
