using System.IO;
using Morion.Document.Spreadsheet;

namespace Morion.Document;

public static partial class MorionDocument
{
    /// <summary>
    /// Creates a forward-only streaming Excel template (<c>.xltx</c>) writer targeting <paramref name="outputStream"/>.
    /// </summary>
    public static StreamingWorkbookWriter CreateStreamingWorkbookTemplate(
        Stream outputStream,
        bool leaveOpen = false,
        StreamingWorkbookOptions? options = null) =>
        MorionSpreadsheet.CreateStreamingTemplate(outputStream, leaveOpen, options);

    /// <summary>
    /// Creates a forward-only streaming Excel template (<c>.xltx</c>) writer targeting a file at <paramref name="outputPath"/>.
    /// </summary>
    public static StreamingWorkbookWriter CreateStreamingWorkbookTemplate(
        string outputPath,
        StreamingWorkbookOptions? options = null) =>
        MorionSpreadsheet.CreateStreamingTemplate(outputPath, options);

    /// <summary>
    /// Verifies a candidate password against an Excel OOXML SHA-512 sheet/workbook protection hash read via <see cref="WorkbookReader"/>.
    /// </summary>
    public static bool VerifyExcelProtectionPassword(
        string password,
        string hashBase64,
        string saltBase64,
        int spinCount,
        string algorithmName = "SHA-512") =>
        MorionSpreadsheet.VerifyProtectionPassword(password, hashBase64, saltBase64, spinCount, algorithmName);

    /// <summary>
    /// Rewrites unprefixed Excel 2010–365 formula functions (such as <c>XLOOKUP</c>, <c>FILTER</c>, <c>SORT</c>, <c>LET</c>, <c>LAMBDA</c>)
    /// with their ECMA-376 XML compatibility prefixes (<c>_xlfn.</c> / <c>_xlfn._xlws.</c> / <c>_xlpm.</c>).
    /// </summary>
    public static string AddExcelFormulaCompatibilityPrefixes(string formula) =>
        MorionSpreadsheet.AddFormulaCompatibilityPrefixes(formula);
}
