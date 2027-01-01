using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 <see cref="SpreadsheetFormulaCatalog"/> 與 <see cref="SpreadsheetFormulaEvaluator.RegisteredFunctionNames"/>
/// 之 100% 雙向對等性、零 <c>#NAME?</c> 覆蓋率、分類索引、排序搜尋與 <c>_xlfn.</c> 正規化行為。
/// </summary>
[TestClass]
public sealed class SpreadsheetFormulaCatalogParityTests
{
    private sealed class FixedTimeProvider(DateTimeOffset fixedUtc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => fixedUtc;
    }

    /// <summary>
    /// 驗證型錄與求值器註冊表之間達成 100% 雙向對等，無漏列、無多餘項目、無重複名稱且嚴格依序排列。
    /// </summary>
    [TestMethod]
    public void Given_FormulaCatalogAndEvaluator_When_ComparingFunctionSets_Then_AchievesBidirectionalParityWithMetadata()
    {
        // Arrange
        IReadOnlyList<SpreadsheetFormulaFunctionInfo> catalog = SpreadsheetFormulaCatalog.AllFunctions;
        IReadOnlyCollection<string> registered = SpreadsheetFormulaEvaluator.RegisteredFunctionNames;

        // Act
        var catalogNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var duplicates = new List<string>();
        for (int i = 0; i < catalog.Count; i++)
        {
            if (!catalogNames.Add(catalog[i].Name))
            {
                duplicates.Add(catalog[i].Name);
            }
        }

        string[] missingFromCatalog = registered
            .Where(name => !catalogNames.Contains(name))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        var registeredSet = new HashSet<string>(registered, StringComparer.OrdinalIgnoreCase);
        string[] missingFromEvaluator = catalog
            .Select(info => info.Name)
            .Where(name => !registeredSet.Contains(name))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        // Assert
        Assert.AreEqual(0, duplicates.Count, $"Duplicate catalog entries: {string.Join(", ", duplicates)}");
        Assert.AreEqual(0, missingFromCatalog.Length, $"Missing from Catalog: {string.Join(", ", missingFromCatalog)}");
        Assert.AreEqual(0, missingFromEvaluator.Length, $"Missing from Evaluator: {string.Join(", ", missingFromEvaluator)}");
        Assert.IsTrue(catalog.Count >= 460, $"Expected >= 460 functions, actual {catalog.Count}.");
        Assert.AreEqual(registered.Count, catalog.Count);

        for (int i = 0; i < catalog.Count; i++)
        {
            SpreadsheetFormulaFunctionInfo item = catalog[i];
            Assert.IsFalse(string.IsNullOrWhiteSpace(item.Name), $"Empty name at index {i}.");
            Assert.AreEqual(item.Name.ToUpperInvariant(), item.Name, $"Non-uppercase canonical name: {item.Name}");
            Assert.IsFalse(string.IsNullOrWhiteSpace(item.Signature), $"Empty signature for {item.Name}.");
            StringAssert.Contains(item.Signature, item.Name, StringComparison.Ordinal);
            Assert.IsFalse(string.IsNullOrWhiteSpace(item.Category), $"Empty category for {item.Name}.");
            Assert.IsFalse(string.IsNullOrWhiteSpace(item.Description), $"Empty description for {item.Name}.");
            if (i > 0)
            {
                Assert.IsTrue(
                    string.CompareOrdinal(catalog[i - 1].Name, item.Name) < 0,
                    $"Catalog not strictly ordinal-sorted between {catalog[i - 1].Name} and {item.Name}.");
            }
        }
    }

    /// <summary>
    /// 驗證對型錄中全部函式執行 <c>={name}()</c> 求值時絕不回傳 <c>#NAME?</c>，且所有離線不支援函式均回傳 <c>#CONNECT!</c> 或 <c>#N/A</c>。
    /// </summary>
    [TestMethod]
    public void Given_EveryCatalogFunction_When_EvaluatingZeroArgCall_Then_NeverReturnsNameErrorAndOfflineStubsReturnExpectedErrors()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets = [new("Sheet1", [])];
        var options = new FormulaEvaluationOptions(
            TimeProvider: new FixedTimeProvider(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero)),
            RandomSeed: 42UL);
        IReadOnlyList<SpreadsheetFormulaFunctionInfo> catalog = SpreadsheetFormulaCatalog.AllFunctions;
        var nameErrors = new List<string>();
        var invalidOfflineStubs = new List<string>();
        int offlineStubCount = 0;

        // Act
        for (int i = 0; i < catalog.Count; i++)
        {
            SpreadsheetFormulaFunctionInfo fn = catalog[i];
            FormulaValue result = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Sheet1", $"={fn.Name}()", options);
            if (result.IsError && string.Equals(result.ErrorCode, FormulaValue.NameError, StringComparison.Ordinal))
            {
                nameErrors.Add(fn.Name);
            }

            if (!fn.IsOfflineSupported)
            {
                offlineStubCount++;
                bool expectedOfflineErr = result.IsError &&
                    (string.Equals(result.ErrorCode, FormulaValue.ConnectError, StringComparison.Ordinal) ||
                     string.Equals(result.ErrorCode, FormulaValue.NotAvailableError, StringComparison.Ordinal));
                if (!expectedOfflineErr)
                {
                    invalidOfflineStubs.Add($"{fn.Name}->{result.Kind}:{result.ErrorCode}");
                }
            }
        }

        // Assert
        Assert.AreEqual(0, nameErrors.Count, $"Functions returned #NAME?: {string.Join(", ", nameErrors)}");
        Assert.IsTrue(offlineStubCount >= 19, $"Expected at least 19 offline stubs, found {offlineStubCount}.");
        Assert.AreEqual(0, invalidOfflineStubs.Count, $"Offline stubs returned unexpected result: {string.Join(", ", invalidOfflineStubs)}");
    }

    /// <summary>
    /// 驗證 <see cref="SpreadsheetFormulaCatalog.Categories"/> 與 <see cref="SpreadsheetFormulaCatalog.GetByCategory"/> 完整涵蓋全型錄且不區分大小寫。
    /// </summary>
    [TestMethod]
    public void Given_CatalogCategories_When_QueryingGetByCategory_Then_PartitionsAllFunctionsCleanly()
    {
        // Arrange
        IReadOnlyList<string> categories = SpreadsheetFormulaCatalog.Categories;

        // Act
        int totalPartitioned = 0;
        for (int i = 0; i < categories.Count; i++)
        {
            IReadOnlyList<SpreadsheetFormulaFunctionInfo> items = SpreadsheetFormulaCatalog.GetByCategory(categories[i]);
            IReadOnlyList<SpreadsheetFormulaFunctionInfo> lowerItems = SpreadsheetFormulaCatalog.GetByCategory(categories[i].ToLowerInvariant());
            Assert.IsTrue(items.Count > 0, $"Category '{categories[i]}' has zero functions.");
            Assert.AreEqual(items.Count, lowerItems.Count);
            totalPartitioned += items.Count;
            if (i > 0)
            {
                Assert.IsTrue(string.CompareOrdinal(categories[i - 1], categories[i]) < 0);
            }
        }

        IReadOnlyList<SpreadsheetFormulaFunctionInfo> emptyUnknown = SpreadsheetFormulaCatalog.GetByCategory("NoSuchCategory");
        IReadOnlyList<SpreadsheetFormulaFunctionInfo> emptyBlank = SpreadsheetFormulaCatalog.GetByCategory("   ");

        // Assert
        Assert.IsTrue(categories.Count >= 10);
        Assert.AreEqual(SpreadsheetFormulaCatalog.AllFunctions.Count, totalPartitioned);
        Assert.AreEqual(0, emptyUnknown.Count);
        Assert.AreEqual(0, emptyBlank.Count);
    }

    /// <summary>
    /// 驗證三參數 <see cref="SpreadsheetFormulaCatalog.Search(string?, string?, int)"/> 依精確、前綴、子字串排序並支援分類過濾與筆數上限。
    /// </summary>
    [TestMethod]
    public void Given_RankedSearchParameters_When_SearchingCatalog_Then_RanksExactThenPrefixThenSubstringAndAppliesFilters()
    {
        // Arrange
        IReadOnlyList<SpreadsheetFormulaFunctionInfo> rankedSum = SpreadsheetFormulaCatalog.Search("SUM", category: null, maxResults: 0);
        // Act
        IReadOnlyList<SpreadsheetFormulaFunctionInfo> mathOnly = SpreadsheetFormulaCatalog.Search("ROUND", category: "Math", maxResults: 0);
        IReadOnlyList<SpreadsheetFormulaFunctionInfo> capped = SpreadsheetFormulaCatalog.Search("SUM", category: null, maxResults: 3);
        IReadOnlyList<SpreadsheetFormulaFunctionInfo> lookupOnly = SpreadsheetFormulaCatalog.Search("LOOKUP", category: "Lookup", maxResults: 0);
        IReadOnlyList<SpreadsheetFormulaFunctionInfo> categoryBrowse = SpreadsheetFormulaCatalog.Search(null, category: "Database", maxResults: 5);

        // Assert
        Assert.AreEqual("SUM", rankedSum[0].Name);
        Assert.IsTrue(rankedSum[1].Name.StartsWith("SUM", StringComparison.Ordinal));
        Assert.IsTrue(rankedSum.Any(f => f.Name == "DSUM"), "Expected substring match DSUM in ranked search.");
        int lastPrefixIdx = -1;
        int firstSubstringIdx = -1;
        for (int i = 1; i < rankedSum.Count; i++)
        {
            bool isPrefix = rankedSum[i].Name.StartsWith("SUM", StringComparison.Ordinal);
            if (isPrefix) lastPrefixIdx = i;
            else if (firstSubstringIdx < 0) firstSubstringIdx = i;
        }
        Assert.IsTrue(lastPrefixIdx > 0 && firstSubstringIdx > lastPrefixIdx);

        Assert.AreEqual("ROUND", mathOnly[0].Name);
        Assert.IsTrue(mathOnly.Any(f => f.Name == "MROUND"), "Expected substring match MROUND in Math category.");
        Assert.IsTrue(mathOnly.All(f => f.Category == "Math"));

        Assert.AreEqual(3, capped.Count);
        Assert.AreEqual("SUM", capped[0].Name);

        Assert.AreEqual("LOOKUP", lookupOnly[0].Name);
        Assert.IsTrue(lookupOnly.Any(f => f.Name == "VLOOKUP"));
        Assert.IsTrue(lookupOnly.Any(f => f.Name == "XLOOKUP"));

        Assert.AreEqual(5, categoryBrowse.Count);
        Assert.IsTrue(categoryBrowse.All(f => f.Category == "Database"));
    }

    /// <summary>
    /// 驗證 <see cref="SpreadsheetFormulaCatalog.TryGet"/> 與 <see cref="SpreadsheetFormulaCatalog.Search(string?, string?, int)"/>
    /// 正確正規化 <c>_xlfn.</c>、<c>_xlfn._xlws.</c>、<c>_xlfn._xlpm.</c> 與前導 <c>'='</c>，並保留 4 參數建構子相容性。
    /// </summary>
    [TestMethod]
    public void Given_XlfnPrefixedNamesAndFourArgRecord_When_QueryingCatalog_Then_NormalizesAndPreservesCompatibility()
    {
        // Arrange
        var fourArgRecord = new SpreadsheetFormulaFunctionInfo("CUSTOM", "CUSTOM()", "Math", "Four-argument constructor check.");

        // Act
        bool foundXlookup = SpreadsheetFormulaCatalog.TryGet("_xlfn.XLOOKUP", out SpreadsheetFormulaFunctionInfo? xlookup);
        bool foundFilter = SpreadsheetFormulaCatalog.TryGet("=_xlfn._xlws.filter", out SpreadsheetFormulaFunctionInfo? filter);
        bool foundLet = SpreadsheetFormulaCatalog.TryGet("_xlfn._xlpm.LET", out SpreadsheetFormulaFunctionInfo? letInfo);
        IReadOnlyList<SpreadsheetFormulaFunctionInfo> searchXlfn = SpreadsheetFormulaCatalog.Search("=_xlfn._xlws.FILTER", category: null, maxResults: 5);
        IReadOnlyList<SpreadsheetFormulaFunctionInfo> prefixXlfn = SpreadsheetFormulaCatalog.Search("_xlfn.XLOO");

        // Assert
        Assert.IsTrue(fourArgRecord.IsOfflineSupported);
        Assert.IsTrue(foundXlookup);
        Assert.IsNotNull(xlookup);
        Assert.AreEqual("XLOOKUP", xlookup.Name);
        Assert.AreEqual("Lookup", xlookup.Category);
        Assert.IsTrue(xlookup.IsOfflineSupported);

        Assert.IsTrue(foundFilter);
        Assert.IsNotNull(filter);
        Assert.AreEqual("FILTER", filter.Name);
        Assert.AreEqual("Dynamic Array", filter.Category);

        Assert.IsTrue(foundLet);
        Assert.IsNotNull(letInfo);
        Assert.AreEqual("LET", letInfo.Name);
        Assert.AreEqual("Logical", letInfo.Category);

        Assert.AreEqual("FILTER", searchXlfn[0].Name);
        Assert.AreEqual(1, prefixXlfn.Count);
        Assert.AreEqual("XLOOKUP", prefixXlfn[0].Name);
    }
}
