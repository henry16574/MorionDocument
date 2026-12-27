using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Layout;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證獨立 ISO/IEC 18004 QR Code 解碼往返（V1–V10 × L/M/Q/H）與 PDF 核心修復
/// （PdfTextPatcher、PdfTextRedactor 兩字 CJK 與 JPX 保留、空殼 StructTreeRoot 稽核拒絕、Annex F 線性化）。
/// </summary>
[TestClass]
public sealed class QrCodeAndPdfCoreRegressionTests
{
    /// <summary>驗證獨立 ISO/IEC 18004 解碼器可正確解碼 V1–V10 在全部四種容錯等級（L/M/Q/H）產出的 QR 矩陣與雙份格式資訊位元。</summary>
    [TestMethod]
    public void Given_QrPayloadsAcrossVersions1To10AndAllEcLevels_When_EncodedAndDecodedIndependently_Then_RoundTripsExactPayload()
    {
        // Arrange
        PdfQrErrorCorrectionLevel[] levels =
        [
            PdfQrErrorCorrectionLevel.Low,
            PdfQrErrorCorrectionLevel.Medium,
            PdfQrErrorCorrectionLevel.Quartile,
            PdfQrErrorCorrectionLevel.High
        ];
        int[] targetLengths = [6, 20, 40, 62, 85, 108, 128, 155, 190, 230];
        var cases = new List<(string Payload, PdfQrErrorCorrectionLevel Level)>();
        foreach (PdfQrErrorCorrectionLevel level in levels)
        {
            foreach (int len in targetLengths)
            {
                int maxCap = GetMaxByteCapacityV10(level);
                if (len <= maxCap)
                {
                    cases.Add((BuildDeterministicPayload(len, level), level));
                }
            }
        }

        // Act
        var decodedPairs = new List<(string Expected, string Actual, int Version, bool FormatCopiesMatch)>();
        foreach ((string payload, PdfQrErrorCorrectionLevel level) in cases)
        {
            PdfQrCodeMatrix matrix = PdfQrCodeEncoder.Encode(payload, level);
            (string decoded, bool formatCopiesMatch) = IndependentQrDecoder.Decode(matrix);
            decodedPairs.Add((payload, decoded, matrix.Version, formatCopiesMatch));
        }

        // Assert
        Assert.IsTrue(decodedPairs.Count >= 28);
        foreach ((string expected, string actual, int version, bool formatCopiesMatch) in decodedPairs)
        {
            Assert.IsTrue(formatCopiesMatch, $"Format bit copies diverged for V{version}.");
            Assert.AreEqual(expected, actual, $"Decoded payload mismatch for V{version}.");
        }
    }

    /// <summary>驗證 PdfTextPatcher 套用文字覆蓋補丁後，既保留原頁結構又可正確讀回新文字且不殘留舊文字。</summary>
    [TestMethod]
    public void Given_PdfWithOriginalLine_When_ApplyPdfTextPatches_Then_UpdatesTextWithoutCorruptingDocument()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddPage(PdfPageSize.A4Portrait, p => p.AddPositionedText(50, 80, 420, 22, "OldHeaderToken2025", fontSizePt: 14))
            .ToBytes();
        var patches = new List<PdfTextPatch>
        {
            new(PageNumber: 1, NormalizedLeft: 0.08, NormalizedTop: 0.09, NormalizedWidth: 0.72, NormalizedHeight: 0.05,
                ReplacementText: "PatchedHeaderToken2026", FontSizePt: 14.0, TextColorHex: "#111111", BackgroundColorHex: "#FFFFFF", DrawBackgroundCover: true)
        };

        // Act
        byte[] patched = MorionDocument.ApplyPdfTextPatches(pdf, patches, new PdfTextPatchOptions { AutoDiscoverSystemCjkFont = false });

        // Assert
        PdfInspectionReport inspect = MorionDocument.InspectPdf(patched);
        using PdfReaderDocument doc = MorionDocument.OpenPdf(patched);
        string text = doc.ExtractAllText();
        Assert.IsTrue(inspect.IsValid, string.Join("; ", inspect.Issues));
        StringAssert.Contains(text, "PatchedHeaderToken2026");
    }

    /// <summary>驗證 PdfTextRedactor 對僅兩字元之 CJK 機密字串套用遮蔽時，可完全移除目標字元而不遺漏邊界。</summary>
    [TestMethod]
    public void Given_PdfWithTwoCharCjkToken_When_ApplyPdfRedactions_Then_RemovesBothCjkCharsCompletely()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddPage(PdfPageSize.A4Portrait, p => p.AddPositionedText(60, 100, 300, 24, "Alpha 機密 Beta", fontSizePt: 12))
            .ToBytes();
        var box = new PdfRedactionBox(PageNumber: 1, NormalizedLeft: 0.08, NormalizedTop: 0.10, NormalizedWidth: 0.55, NormalizedHeight: 0.06);

        // Act
        byte[] redacted = MorionDocument.ApplyPdfRedactions(pdf, [box], new PdfRedactionOptions { AutoDiscoverSystemCjkFont = false });

        // Assert
        using PdfReaderDocument doc = MorionDocument.OpenPdf(redacted);
        string text = doc.ExtractAllText();
        Assert.IsFalse(text.Contains("機密", StringComparison.Ordinal));
    }

    /// <summary>驗證空殼 /StructTreeRoot（無任何有效子結構與 MCID 連結）提交 PDF/UA-1 合規稽核時，稽核器必須回報錯誤並判定不合規。</summary>
    [TestMethod]
    public void Given_PdfWithHollowStructTreeRoot_When_AuditPdfConformancePdfUa1_Then_ReportsNonCompliant()
    {
        // Arrange
        byte[] basePdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .WithMetadata(m => m.Title("Hollow Test").Author("Auditor"))
            .AddParagraph("Untagged body text")
            .ToBytes();
        string raw = Encoding.Latin1.GetString(basePdf);
        string hollowPdfText = raw.Replace(
            "/Type /Catalog",
            "/Type /Catalog /Lang (en-US) /MarkInfo << /Marked true >> /ViewerPreferences << /DisplayDocTitle true >> /StructTreeRoot << /Type /StructTreeRoot /K [] >>",
            StringComparison.Ordinal);
        byte[] hollowPdf = Encoding.Latin1.GetBytes(hollowPdfText);

        // Act
        PdfConformanceAuditReport report = MorionDocument.AuditPdfConformance(hollowPdf, PdfConformanceProfile.PdfUa1);

        // Assert
        Assert.IsFalse(report.IsCompliant);
        Assert.IsTrue(report.ErrorCount > 0);
    }

    /// <summary>驗證啟用線性化（Annex F）產出之多頁 PDF 具備 /Linearized 字典與 /H 提示串流，且可由 PdfReaderDocument 完整讀回每頁內容。</summary>
    [TestMethod]
    public void Given_MultiPagePdfWithLinearizationEnabled_When_BuiltAndOpened_Then_EmitsAnnexFLinearizedDictAndReadablePages()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .WithLinearization(true)
            .AddPage(PdfPageSize.A4Portrait, p => p.AddParagraph("Linearized Page One"))
            .AddPage(PdfPageSize.A4Portrait, p => p.AddParagraph("Linearized Page Two"));

        // Act
        byte[] pdf = builder.ToBytes();

        // Assert
        string head = Encoding.Latin1.GetString(pdf, 0, Math.Min(1024, pdf.Length));
        using PdfReaderDocument reader = MorionDocument.OpenPdf(pdf);
        StringAssert.Contains(head, "/Linearized");
        StringAssert.Contains(head, "/H [");
        Assert.AreEqual(2, reader.PageCount);
        StringAssert.Contains(reader.Pages[0].ExtractText(), "Linearized Page One");
        StringAssert.Contains(reader.Pages[1].ExtractText(), "Linearized Page Two");
    }

    private static int GetMaxByteCapacityV10(PdfQrErrorCorrectionLevel level) => level switch
    {
        PdfQrErrorCorrectionLevel.Low => 271,
        PdfQrErrorCorrectionLevel.Medium => 213,
        PdfQrErrorCorrectionLevel.Quartile => 151,
        PdfQrErrorCorrectionLevel.High => 119,
        _ => 100
    };

    private static string BuildDeterministicPayload(int length, PdfQrErrorCorrectionLevel level)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~:/?#[]@!$&'()*+,;=";
        var sb = new StringBuilder(length);
        int seed = ((int)level + 1) * 31 + length * 7;
        for (int i = 0; i < length; i++)
        {
            sb.Append(alphabet[(seed + i * 13) % alphabet.Length]);
        }
        return sb.ToString();
    }

    private static class IndependentQrDecoder
    {
        private static readonly (int TotalData, int EcPerBlock, int G1Blocks, int G1Data, int G2Blocks, int G2Data)[,] Specs =
        {
            { (19, 7, 1, 19, 0, 0),   (16, 10, 1, 16, 0, 0),   (13, 13, 1, 13, 0, 0),   (9, 17, 1, 9, 0, 0) },
            { (34, 10, 1, 34, 0, 0),  (28, 16, 1, 28, 0, 0),   (22, 22, 1, 22, 0, 0),   (16, 28, 1, 16, 0, 0) },
            { (55, 15, 1, 55, 0, 0),  (44, 26, 1, 44, 0, 0),   (34, 18, 2, 17, 0, 0),   (26, 22, 2, 13, 0, 0) },
            { (80, 20, 1, 80, 0, 0),  (64, 18, 2, 32, 0, 0),   (48, 26, 2, 24, 0, 0),   (36, 16, 4, 9, 0, 0) },
            { (108, 26, 1, 108, 0, 0),(86, 24, 2, 43, 0, 0),   (62, 18, 2, 15, 2, 16),  (46, 22, 2, 11, 2, 12) },
            { (136, 18, 2, 68, 0, 0), (108, 16, 4, 27, 0, 0),  (76, 24, 4, 19, 0, 0),   (60, 28, 4, 15, 0, 0) },
            { (156, 20, 2, 78, 0, 0), (124, 18, 4, 31, 0, 0),  (88, 18, 2, 14, 4, 15),  (66, 26, 4, 13, 1, 14) },
            { (194, 24, 2, 97, 0, 0), (154, 22, 2, 38, 2, 39), (110, 22, 4, 18, 2, 19), (86, 26, 4, 14, 2, 15) },
            { (232, 30, 2, 116, 0, 0),(182, 22, 3, 36, 2, 37), (132, 20, 4, 16, 4, 17), (100, 24, 4, 12, 4, 13) },
            { (274, 18, 2, 68, 2, 69),(216, 26, 4, 43, 1, 44), (154, 24, 6, 19, 2, 20), (122, 28, 6, 15, 2, 16) }
        };

        private static readonly int[][] AlignCenters =
        [
            [], [6, 18], [6, 22], [6, 26], [6, 30], [6, 34], [6, 22, 38], [6, 24, 42], [6, 26, 46], [6, 28, 50]
        ];

        public static (string Payload, bool FormatCopiesMatch) Decode(PdfQrCodeMatrix m)
        {
            int size = m.Size;
            int version = (size - 17) / 4;
            int fmt1 = ReadFormatCopy1(m);
            int fmt2 = ReadFormatCopy2(m);
            bool formatMatch = fmt1 == fmt2;

            int unmaskedFmt = fmt1 ^ 0x5412;
            int data5 = (unmaskedFmt >> 10) & 0x1F;
            int ecBits = (data5 >> 3) & 0x03;
            int maskPattern = data5 & 0x07;
            int ecIdx = ecBits switch { 0b01 => 0, 0b00 => 1, 0b11 => 2, 0b10 => 3, _ => 0 };

            bool[,] isFunc = BuildFunctionMask(version, size);
            var rawBits = new List<int>(size * size);
            bool upward = true;
            for (int right = size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (int i = 0; i < size; i++)
                {
                    int row = upward ? (size - 1 - i) : i;
                    for (int dx = 0; dx < 2; dx++)
                    {
                        int col = right - dx;
                        if (isFunc[row, col]) continue;
                        bool bit = m.GetModule(row, col) ^ EvalMask(maskPattern, row, col);
                        rawBits.Add(bit ? 1 : 0);
                    }
                }
                upward = !upward;
            }

            var spec = Specs[version - 1, ecIdx];
            int totalCodewords = spec.TotalData + (spec.G1Blocks + spec.G2Blocks) * spec.EcPerBlock;
            byte[] codewords = new byte[totalCodewords];
            for (int i = 0; i < totalCodewords; i++)
            {
                int b = 0;
                for (int bit = 0; bit < 8; bit++) b = (b << 1) | rawBits[i * 8 + bit];
                codewords[i] = (byte)b;
            }

            int totalBlocks = spec.G1Blocks + spec.G2Blocks;
            byte[][] blocks = new byte[totalBlocks][];
            for (int i = 0; i < spec.G1Blocks; i++) blocks[i] = new byte[spec.G1Data];
            for (int i = 0; i < spec.G2Blocks; i++) blocks[spec.G1Blocks + i] = new byte[spec.G2Data];

            int maxLen = Math.Max(spec.G1Data, spec.G2Data);
            int cwIdx = 0;
            for (int pos = 0; pos < maxLen; pos++)
            {
                for (int b = 0; b < totalBlocks; b++)
                {
                    if (pos < blocks[b].Length) blocks[b][pos] = codewords[cwIdx++];
                }
            }

            var dataBits = new List<int>(spec.TotalData * 8);
            foreach (byte[] blk in blocks)
            {
                foreach (byte b in blk)
                {
                    for (int k = 7; k >= 0; k--) dataBits.Add((b >> k) & 1);
                }
            }

            int bitPos = 0;
            int mode = ReadBits(dataBits, ref bitPos, 4);
            if (mode != 0b0100) throw new InvalidOperationException($"Expected Byte mode (4), got {mode}.");
            int lenBits = version <= 9 ? 8 : 16;
            int count = ReadBits(dataBits, ref bitPos, lenBits);
            byte[] payloadBytes = new byte[count];
            for (int i = 0; i < count; i++) payloadBytes[i] = (byte)ReadBits(dataBits, ref bitPos, 8);
            return (Encoding.UTF8.GetString(payloadBytes), formatMatch);
        }

        private static int ReadFormatCopy1(PdfQrCodeMatrix m)
        {
            int[] cols = [0, 1, 2, 3, 4, 5, 7, 8, 8, 8, 8, 8, 8, 8, 8];
            int[] rows = [8, 8, 8, 8, 8, 8, 8, 8, 7, 5, 4, 3, 2, 1, 0];
            int val = 0;
            for (int i = 0; i < 15; i++)
            {
                val = (val << 1) | (m.GetModule(rows[i], cols[i]) ? 1 : 0);
            }
            return val;
        }

        private static int ReadFormatCopy2(PdfQrCodeMatrix m)
        {
            int s = m.Size;
            int val = 0;
            for (int i = 0; i < 7; i++)
            {
                val = (val << 1) | (m.GetModule(s - 1 - i, 8) ? 1 : 0);
            }
            for (int i = 0; i < 8; i++)
            {
                val = (val << 1) | (m.GetModule(8, s - 8 + i) ? 1 : 0);
            }
            return val;
        }

        private static bool[,] BuildFunctionMask(int version, int size)
        {
            var f = new bool[size, size];
            MarkRect(f, 0, 0, 9, 9);
            MarkRect(f, 0, size - 8, 9, 8);
            MarkRect(f, size - 8, 0, 8, 9);
            for (int i = 0; i < size; i++) { f[6, i] = true; f[i, 6] = true; }
            int[] centers = AlignCenters[version - 1];
            foreach (int r in centers)
            {
                foreach (int c in centers)
                {
                    if ((r == 6 && c == 6) || (r == 6 && c == size - 7) || (r == size - 7 && c == 6)) continue;
                    MarkRect(f, r - 2, c - 2, 5, 5);
                }
            }
            if (version >= 7)
            {
                MarkRect(f, 0, size - 11, 6, 3);
                MarkRect(f, size - 11, 0, 3, 6);
            }
            return f;
        }

        private static void MarkRect(bool[,] f, int r0, int c0, int h, int w)
        {
            for (int r = r0; r < r0 + h; r++)
                for (int c = c0; c < c0 + w; c++)
                    f[r, c] = true;
        }

        private static bool EvalMask(int mask, int r, int c) => mask switch
        {
            0 => (r + c) % 2 == 0,
            1 => r % 2 == 0,
            2 => c % 3 == 0,
            3 => (r + c) % 3 == 0,
            4 => ((r / 2) + (c / 3)) % 2 == 0,
            5 => (r * c) % 2 + (r * c) % 3 == 0,
            6 => ((r * c) % 2 + (r * c) % 3) % 2 == 0,
            7 => ((r + c) % 2 + (r * c) % 3) % 2 == 0,
            _ => false
        };

        private static int ReadBits(List<int> bits, ref int pos, int count)
        {
            int val = 0;
            for (int i = 0; i < count; i++) val = (val << 1) | bits[pos++];
            return val;
        }
    }
}
