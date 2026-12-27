using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Templates;

namespace Morion.Document.Tests;

[TestClass]
public sealed class TemplateEditorTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace CtNs = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/package/2006/relationships";

    private static readonly string[][] WordAppendRowNotebook = { new[] { "Notebook", "5" } };
    private static readonly string[][] WordAppendRowEraser = { new[] { "Eraser", "3" } };
    private static readonly string[] ExpectedSheetNames = { "Summary" };
    private static readonly object?[][] WorkbookAppendRows =
    {
        new object?[] { "Support", 150.25, true },
        new object?[] { "Training", 50.0, false }
    };

    /// <summary>
    /// 測試 WordTemplateEditor 跨 Run 拆分替換應正確取代主文件、頁首、頁尾與註腳的佔位符並保留格式且通過 OpenXmlValidator 驗證。
    /// </summary>
    [TestMethod]
    public void Given_WordTemplateWithSplitRunsAndFootnotes_When_ReplacingAll_Then_UpdatesAllPartsAndValidatesZeroErrors()
    {
        // Arrange
        byte[] baseDocx = MorionDocument.CreateWord()
            .WithMetadata(m => m.CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithHeader("Hdr {{CLIENT}}")
            .WithFooter("Ftr {{YEAR}}")
            .AddParagraph("Placeholder")
            .ToBytes();

        byte[] template = MutateZip(baseDocx, entries =>
        {
            XDocument docXml = ParseXml(entries["word/document.xml"]);
            XElement p = docXml.Descendants(W + "p").First();
            p.Elements(W + "r").Remove();
            p.Add(
                new XElement(W + "r", new XElement(W + "rPr", new XElement(W + "b")), new XElement(W + "t", "Hello {{")),
                new XElement(W + "r", new XElement(W + "t", "CLIE")),
                new XElement(W + "r", new XElement(W + "t", "NT}}!")));
            entries["word/document.xml"] = SerializeXml(docXml);

            var footnotesDoc = new XDocument(
                new XDeclaration("1.0", "utf-8", "yes"),
                new XElement(W + "footnotes",
                    new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
                    new XElement(W + "footnote", new XAttribute(W + "type", "separator"), new XAttribute(W + "id", "-1"),
                        new XElement(W + "p", new XElement(W + "r", new XElement(W + "separator")))),
                    new XElement(W + "footnote", new XAttribute(W + "type", "continuationSeparator"), new XAttribute(W + "id", "0"),
                        new XElement(W + "p", new XElement(W + "r", new XElement(W + "continuationSeparator")))),
                    new XElement(W + "footnote", new XAttribute(W + "id", "1"),
                        new XElement(W + "p",
                            new XElement(W + "r", new XElement(W + "t", "Note {{")),
                            new XElement(W + "r", new XElement(W + "t", "YEAR}}"))))));
            entries["word/footnotes.xml"] = SerializeXml(footnotesDoc);

            XDocument ct = ParseXml(entries["[Content_Types].xml"]);
            ct.Root!.Add(new XElement(CtNs + "Override",
                new XAttribute("PartName", "/word/footnotes.xml"),
                new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.footnotes+xml")));
            entries["[Content_Types].xml"] = SerializeXml(ct);

            XDocument rels = ParseXml(entries["word/_rels/document.xml.rels"]);
            rels.Root!.Add(new XElement(RelNs + "Relationship",
                new XAttribute("Id", "rId99"),
                new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/footnotes"),
                new XAttribute("Target", "footnotes.xml")));
            entries["word/_rels/document.xml.rels"] = SerializeXml(rels);
        });

        // Act
        using var inStream = new MemoryStream(template);
        using var outStream = new MemoryStream();
        WordTemplateEditor.Open(inStream)
            .ReplaceAll(new Dictionary<string, string>
            {
                ["{{CLIENT}}"] = "Contoso",
                ["{{YEAR}}"] = "2026"
            })
            .Save(outStream);
        byte[] result = outStream.ToArray();

        // Assert
        AssertValidPackage(result, OoxmlDocumentKind.Word);
        StringAssert.Contains(ExtractText(result), "Hello Contoso!");
        StringAssert.Contains(ReadEntryText(result, "word/header1.xml"), "Hdr Contoso");
        StringAssert.Contains(ReadEntryText(result, "word/footer1.xml"), "Ftr 2026");
        StringAssert.Contains(ReadEntryText(result, "word/footnotes.xml"), "Note 2026");
    }

    /// <summary>
    /// 測試 WordTemplateEditor 替換圖片、依標題或索引追加表格列、新增與移除段落皆能保持結構正確並通過 OpenXmlValidator 驗證。
    /// </summary>
    [TestMethod]
    public void Given_WordTemplateWithTableAndImage_When_EditingContent_Then_PreservesLayoutAndValidatesZeroErrors()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(32, 24);
        byte[] jpg = OoxmlTestFixtures.CreateMinimalJpegHeader(64, 48);
        byte[] template = MorionDocument.CreateWord()
            .WithMetadata(m => m.CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddParagraph("Keep me")
            .AddParagraph("[[REMOVE_MARKER]]")
            .AddTable(t => t
                .Style(WordTablePreset.HeaderAccent)
                .AddHeaderRow("Item", "Qty")
                .AddRow("Pen", "10"))
            .AddImage(png, img => img.WidthInches(2.0))
            .ToBytes();

        // Act
        byte[] result = WordTemplateEditor.Open(template)
            .ReplaceImage("1", jpg)
            .AppendTableRows(0, WordAppendRowNotebook)
            .AppendTableRowsByHeader("Item", WordAppendRowEraser)
            .AppendParagraph(p => p.AddRun("Appended Summary", r => r.Bold()))
            .RemoveParagraphContaining("[[REMOVE_MARKER]]")
            .ToBytes();

        // Assert
        AssertValidPackage(result, OoxmlDocumentKind.Word);
        string extracted = ExtractText(result);
        Assert.IsFalse(extracted.Contains("[[REMOVE_MARKER]]", StringComparison.Ordinal));
        StringAssert.Contains(extracted, "Notebook");
        StringAssert.Contains(extracted, "Eraser");
        StringAssert.Contains(extracted, "Appended Summary");
        StringAssert.Contains(ReadEntryText(result, "word/_rels/document.xml.rels"), "media/image1.jpg");
    }

    /// <summary>
    /// 測試 WordTemplateEditor 移除含有 sectPr 之段落時應保留分節定義不遺失。
    /// </summary>
    [TestMethod]
    public void Given_WordParagraphContainingSectPr_When_RemoveParagraphContainingCalled_Then_PreservesSectPr()
    {
        // Arrange
        byte[] baseDocx = MorionDocument.CreateWord().AddParagraph("Before").ToBytes();
        byte[] template = MutateZip(baseDocx, entries =>
        {
            XDocument docXml = ParseXml(entries["word/document.xml"]);
            XElement p = docXml.Descendants(W + "p").First();
            p.AddFirst(new XElement(W + "pPr",
                new XElement(W + "sectPr", new XElement(W + "pgSz", new XAttribute(W + "w", "11906"), new XAttribute(W + "h", "16838")))));
            p.Descendants(W + "t").First().Value = "DELETE_ME";
            entries["word/document.xml"] = SerializeXml(docXml);
        });

        // Act
        byte[] result = WordTemplateEditor.Open(template)
            .RemoveParagraphContaining("DELETE_ME")
            .ToBytes();

        // Assert
        XDocument outDoc = ParseXmlBytes(result, "word/document.xml");
        Assert.IsFalse(ExtractText(result).Contains("DELETE_ME", StringComparison.Ordinal));
        Assert.AreEqual(2, outDoc.Descendants(W + "sectPr").Count());
    }

    /// <summary>
    /// 測試 PresentationTemplateEditor 複製含備忘稿之投影片應建立獨立 notesSlide、正確重排與刪除並通過 OpenXmlValidator 驗證。
    /// </summary>
    [TestMethod]
    public void Given_PresentationWithNotesAndImage_When_DuplicatingReorderingDeletingAndReplacing_Then_ValidatesZeroErrors()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(32, 24);
        byte[] jpg = OoxmlTestFixtures.CreateMinimalJpegHeader(64, 48);
        byte[] basePptx = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSlide(s => s
                .Title("Slide {{N}}")
                .AddImage(png, 1.0, 1.8, 3.0, 2.0)
                .WithSpeakerNotes("Notes {{N}}"))
            .AddSlide(s => s
                .Title("Second Slide")
                .WithSpeakerNotes("Second notes"))
            .ToBytes();

        byte[] template = MutateZip(basePptx, entries =>
        {
            XDocument s1 = ParseXml(entries["ppt/slides/slide1.xml"]);
            XElement titleP = s1.Descendants(A + "p").First();
            XElement origRun = titleP.Elements(A + "r").First();
            XElement? rPr = origRun.Element(A + "rPr");
            origRun.ReplaceWith(
                new XElement(A + "r", rPr is not null ? new XElement(rPr) : null, new XElement(A + "t", "Slide {{")),
                new XElement(A + "r", rPr is not null ? new XElement(rPr) : null, new XElement(A + "t", "N}}")));
            entries["ppt/slides/slide1.xml"] = SerializeXml(s1);
        });

        // Act
        PresentationTemplateEditor editor = PresentationTemplateEditor.Open(template)
            .ReplaceText("{{N}}", "One")
            .ReplaceImage("image1.png", jpg)
            .DuplicateSlide(1)
            .UpdateSpeakerNotes(2, "Cloned Slide Notes")
            .ReorderSlides(2, 1, 3)
            .DeleteSlide(3);

        byte[] result = editor.ToBytes();

        // Assert
        Assert.AreEqual(2, editor.SlideCount);
        AssertValidPackage(result, OoxmlDocumentKind.Presentation);
        StringAssert.Contains(ReadEntryText(result, "ppt/notesSlides/notesSlide1.xml"), "Notes One");
        StringAssert.Contains(ReadEntryText(result, "ppt/notesSlides/notesSlide3.xml"), "Cloned Slide Notes");
        Assert.IsNull(ReadEntryTextOrNull(result, "ppt/slides/slide2.xml"));
        Assert.IsNull(ReadEntryTextOrNull(result, "ppt/notesSlides/notesSlide2.xml"));
    }

    /// <summary>
    /// 測試原本不含備忘稿的簡報呼叫 UpdateSpeakerNotes 時應建立獨立 theme2 與 notesMaster1 且通過 OpenXmlValidator 驗證。
    /// </summary>
    [TestMethod]
    public void Given_PresentationWithoutNotes_When_UpdatingSpeakerNotes_Then_CreatesNotesMasterWithDedicatedTheme()
    {
        // Arrange
        byte[] template = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSlide(s => s.Title("Plain Slide"))
            .ToBytes();

        // Act
        byte[] result = PresentationTemplateEditor.Open(template)
            .UpdateSpeakerNotes(1, "Newly added speaker note\nSecond line")
            .ToBytes();

        // Assert
        AssertValidPackage(result, OoxmlDocumentKind.Presentation);
        StringAssert.Contains(ReadEntryText(result, "ppt/notesMasters/_rels/notesMaster1.xml.rels"), "../theme/theme2.xml");
        StringAssert.Contains(ReadEntryText(result, "ppt/notesSlides/notesSlide1.xml"), "Newly added speaker note");
    }

    /// <summary>
    /// 測試 WorkbookTemplateEditor 替換共享字串、富文字 run、inlineStr、更新儲存格、公式與追加列並通過 OpenXmlValidator 驗證。
    /// </summary>
    [TestMethod]
    public void Given_WorkbookTemplate_When_ReplacingTextSettingCellsFormulasAndAppendingRows_Then_ValidatesZeroErrors()
    {
        // Arrange
        byte[] baseXlsx = MorionDocument.CreateWorkbook()
            .WithMetadata(m => m.CreatedUtc(OoxmlTestFixtures.FixedUtc).ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSheet("Summary", ws => ws
                .AddHeaderRow("Item", "Amount", "Active")
                .Cell("A2", c => c.Text("{{ITEM}}").Bold().Fill(DocumentFluentPalette.BrandPrimaryTint))
                .Cell("B2", c => c.Number(100).NumberFormat("#,##0.00"))
                .Cell("C2", c => c.Boolean(true)))
            .ToBytes();

        byte[] template = MutateZip(baseXlsx, entries =>
        {
            XDocument sst = ParseXml(entries["xl/sharedStrings.xml"]);
            sst.Root!.Add(new XElement(S + "si",
                new XElement(S + "r", new XElement(S + "t", "Rich {{")),
                new XElement(S + "r", new XElement(S + "t", "TAG}}"))));
            sst.Root.SetAttributeValue("count", "5");
            sst.Root.SetAttributeValue("uniqueCount", "5");
            entries["xl/sharedStrings.xml"] = SerializeXml(sst);

            XDocument sheet1 = ParseXml(entries["xl/worksheets/sheet1.xml"]);
            XElement sheetData = sheet1.Descendants(S + "sheetData").First();
            sheetData.Add(new XElement(S + "row", new XAttribute("r", "3"),
                new XElement(S + "c", new XAttribute("r", "A3"), new XAttribute("t", "inlineStr"),
                    new XElement(S + "is", new XElement(S + "t", "Inline {{TAG}}")))));
            entries["xl/worksheets/sheet1.xml"] = SerializeXml(sheet1);
        });

        // Act
        WorkbookTemplateEditor editor = WorkbookTemplateEditor.Open(template)
            .ReplaceAll(new Dictionary<string, string>
            {
                ["{{ITEM}}"] = "Server License",
                ["{{TAG}}"] = "Q4"
            })
            .SetCellValue("Summary", "B2", 250.75)
            .SetCellValue("Summary", "D2", "Added Note")
            .SetCellValue("Summary", "C2", false)
            .AppendRows("Summary", WorkbookAppendRows)
            .SetCellFormula("Summary", "B6", "=SUM(B2:B5)")
            .SetFullCalcOnLoad(true);

        byte[] result = editor.ToBytes();

        // Assert
        CollectionAssert.AreEqual(ExpectedSheetNames, editor.SheetNames.ToArray());
        AssertValidPackage(result, OoxmlDocumentKind.Spreadsheet);
        string sstText = ReadEntryText(result, "xl/sharedStrings.xml");
        StringAssert.Contains(sstText, "Server License");
        StringAssert.Contains(sstText, "Rich Q4");
        StringAssert.Contains(sstText, "Added Note");
        string sheet1Text = ReadEntryText(result, "xl/worksheets/sheet1.xml");
        StringAssert.Contains(sheet1Text, "Inline Q4");
        Assert.IsTrue(XDocument.Parse(sheet1Text).Descendants(S + "f").Any(e => e.Value == "SUM(B2:B5)"));
        StringAssert.Contains(ReadEntryText(result, "xl/workbook.xml"), "fullCalcOnLoad=\"1\"");
    }

    private static void AssertValidPackage(byte[] bytes, OoxmlDocumentKind expectedKind)
    {
        using var ms = new MemoryStream(bytes);
        OoxmlValidationReport morionReport = MorionDocument.Validate(ms, expectedKind);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, expectedKind);
        Assert.IsTrue(morionReport.IsValid, string.Join("; ", morionReport.Issues));
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
    }

    private static string ExtractText(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes);
        return MorionDocument.ExtractText(ms);
    }

    private static byte[] MutateZip(byte[] sourceBytes, Action<Dictionary<string, byte[]>> mutate)
    {
        var entries = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        using (var ms = new MemoryStream(sourceBytes))
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Read))
        {
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                using Stream s = entry.Open();
                using var copy = new MemoryStream();
                s.CopyTo(copy);
                entries[entry.FullName.Replace('\\', '/')] = copy.ToArray();
            }
        }

        mutate(entries);

        using var outMs = new MemoryStream();
        using (var outZip = new ZipArchive(outMs, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (KeyValuePair<string, byte[]> kvp in entries)
            {
                ZipArchiveEntry e = outZip.CreateEntry(kvp.Key, CompressionLevel.Optimal);
                e.LastWriteTime = OoxmlTestFixtures.FixedUtc;
                using Stream es = e.Open();
                es.Write(kvp.Value, 0, kvp.Value.Length);
            }
        }

        return outMs.ToArray();
    }

    private static XDocument ParseXml(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes);
        return OoxmlXmlSecurity.LoadSecureXDocument(ms);
    }

    private static XDocument ParseXmlBytes(byte[] zipBytes, string entryPath)
    {
        using var ms = new MemoryStream(zipBytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        ZipArchiveEntry? entry = zip.GetEntry(entryPath);
        Assert.IsNotNull(entry, $"Missing ZIP entry {entryPath}");
        using Stream s = entry.Open();
        return OoxmlXmlSecurity.LoadSecureXDocument(s);
    }

    private static byte[] SerializeXml(XDocument doc)
    {
        using var ms = new MemoryStream();
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false),
            Indent = false,
            OmitXmlDeclaration = false,
            CloseOutput = false
        };
        using (var writer = XmlWriter.Create(ms, settings))
        {
            doc.Save(writer);
        }

        return ms.ToArray();
    }

    private static string ReadEntryText(byte[] zipBytes, string entryPath) =>
        ReadEntryTextOrNull(zipBytes, entryPath)
        ?? throw new AssertFailedException($"Missing ZIP entry '{entryPath}'.");

    private static string? ReadEntryTextOrNull(byte[] zipBytes, string entryPath)
    {
        using var ms = new MemoryStream(zipBytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        ZipArchiveEntry? entry = zip.GetEntry(entryPath);
        if (entry is null)
        {
            return null;
        }

        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
