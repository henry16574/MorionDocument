using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Morion.Document.Pdf.Layout;

/// <summary>1D linear barcode symbologies supported by <see cref="PdfBarcodeEncoder"/>.</summary>
public enum PdfBarcodeSymbology
{
    /// <summary>Represents the code128 member.</summary>
    Code128 = 0,
    /// <summary>Represents the code39 member.</summary>
    Code39 = 1,
    /// <summary>Represents the ean13 member.</summary>
    Ean13 = 2
}

/// <summary>Immutable 1D module bar sequence produced by <see cref="PdfBarcodeEncoder"/>.</summary>
public readonly record struct PdfBarcodePattern(PdfBarcodeSymbology Symbology, string EncodedText, bool[] Bars);

/// <summary>
/// Pure-managed, zero-dependency, NativeAOT-compatible 1D barcode encoder (Code 128, Code 39, EAN-13)
/// with native PDF vector bar rendering.
/// </summary>
public static class PdfBarcodeEncoder
{
    private static readonly string[] Code128Patterns =
    [
        "11011001100","11001101100","11001100110","10010011000","10010001100","10001001100","10011001000","10011000100",
        "10001100100","11001001000","11001000100","11000100100","10110011100","10011011100","10011001110","10111001100",
        "10011101100","10011100110","11001110010","11001011100","11001001110","11011100100","11001110100","11101101110",
        "11101001100","11100101100","11100100110","11101100100","11100110100","11100110010","11011011000","11011000110",
        "11000110110","10100011000","10001011000","10001000110","10110001000","10001101000","10001100010","11010001000",
        "11000101000","11000100010","10110111000","10110001110","10001101110","10111011000","10111000110","10001110110",
        "11101110110","11010001110","11000101110","11011101000","11011100010","11011101110","11101011000","11101000110",
        "11100010110","11101101000","11101100010","11100011010","11101111010","11001000010","11110001010","10100110000",
        "10100001100","10010110000","10010000110","10000101100","10000100110","10110010000","10110000100","10011010000",
        "10011000010","10000110100","10000110010","11000010010","11001010000","11110111010","11000010100","10001111010",
        "10100111100","10010111100","10010011110","10111100100","10011110100","10011110010","11110100100","11110010100",
        "11110010010","11011011110","11011110110","11110110110","10101111000","10100011110","10001011110","10111101000",
        "10111100010","11110101000","11110100010","10111011110","10111101110","11101011110","11110101110","11010000100",
        "11010010000","11010011100","1100011101011"
    ];

    private static readonly Dictionary<char, string> Code39Patterns = new()
    {
        ['0']="101001101101",['1']="110100101011",['2']="101100101011",['3']="110110010101",['4']="101001101011",
        ['5']="110100110101",['6']="101100110101",['7']="101001011011",['8']="110100101101",['9']="101100101101",
        ['A']="110101001011",['B']="101101001011",['C']="110110100101",['D']="101011001011",['E']="110101100101",
        ['F']="101101100101",['G']="101010011011",['H']="110101001101",['I']="101101001101",['J']="101011001101",
        ['K']="110101010011",['L']="101101010011",['M']="110110101001",['N']="101011010011",['O']="110101101001",
        ['P']="101101101001",['Q']="101010110011",['R']="110101011001",['S']="101101011001",['T']="101011011001",
        ['U']="110010101011",['V']="100110101011",['W']="110011010101",['X']="100101101011",['Y']="110010110101",
        ['Z']="100110110101",['-']="100101011011",['.']="110010101101",[' ']="100110101101",['$']="100100100101",
        ['/']="100100101001",['+']="100101001001",['%']="101001001001",['*']="100101101101"
    };

    private static readonly string[] EanLeftL = ["0001101","0011001","0010011","0111101","0100011","0110001","0101111","0111011","0110111","0001011"];
    private static readonly string[] EanLeftG = ["0100111","0110011","0011011","0100001","0011101","0111001","0000101","0010001","0001001","0010111"];
    private static readonly string[] EanRightR = ["1110010","1100110","1101100","1000010","1011100","1001110","1010000","1000100","1001000","1110100"];
    private static readonly string[] EanParity = ["LLLLLL","LLGLGG","LLGGLG","LLGGGL","LGLLGG","LGGLLG","LGGGLL","LGLGLG","LGLGGL","LGGLGL"];

    /// <summary>Encodes <paramref name="payload"/> using the requested 1D barcode symbology.</summary>
    public static PdfBarcodePattern Encode(string payload, PdfBarcodeSymbology symbology = PdfBarcodeSymbology.Code128)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(payload);
        return symbology switch
        {
            PdfBarcodeSymbology.Code128 => EncodeCode128(payload),
            PdfBarcodeSymbology.Code39 => EncodeCode39(payload),
            PdfBarcodeSymbology.Ean13 => EncodeEan13(payload),
            _ => throw new ArgumentOutOfRangeException(nameof(symbology), symbology, "Unsupported barcode symbology.")
        };
    }

    internal static void RenderPdfVector(
        StringBuilder stream,
        double pageHeightPt,
        double xPt,
        double yTopPt,
        double widthPt,
        double heightPt,
        string payload,
        PdfBarcodeSymbology symbology,
        bool showLabel,
        string foregroundHex,
        string? backgroundHex)
    {
        PdfBarcodePattern pattern = Encode(payload, symbology);
        if (!string.IsNullOrWhiteSpace(backgroundHex))
            PdfWriterEngine.DrawRectTopDown(stream, pageHeightPt, xPt, yTopPt, widthPt, heightPt, backgroundHex, null, 0.0, 0.0);

        double labelH = showLabel ? Math.Min(12.0, heightPt * 0.25) : 0.0;
        double barAreaH = Math.Max(8.0, heightPt - labelH - (showLabel ? 2.0 : 0.0));
        double padX = Math.Min(8.0, widthPt * 0.05);
        double barAreaW = Math.Max(12.0, widthPt - padX * 2.0);
        double modW = barAreaW / Math.Max(1, pattern.Bars.Length);
        double pdfBarBottom = pageHeightPt - yTopPt - barAreaH;

        stream.Append("q ").Append(PdfWriterEngine.FormatColorOp(foregroundHex, false)).Append('\n');
        int i = 0;
        while (i < pattern.Bars.Length)
        {
            if (!pattern.Bars[i]) { i++; continue; }
            int start = i;
            while (i < pattern.Bars.Length && pattern.Bars[i]) i++;
            double rx = xPt + padX + start * modW;
            double rw = (i - start) * modW;
            stream.Append(CultureInfo.InvariantCulture,
                $"{PdfWriterEngine.FormatNum(rx)} {PdfWriterEngine.FormatNum(pdfBarBottom)} {PdfWriterEngine.FormatNum(rw)} {PdfWriterEngine.FormatNum(barAreaH)} re ");
        }
        stream.Append("f Q\n");

        if (showLabel && !string.IsNullOrEmpty(pattern.EncodedText))
        {
            double fs = Math.Clamp(labelH * 0.78, 6.5, 10.5);
            double baselineY = yTopPt + barAreaH + 2.0 + fs * 0.85;
            PdfWriterEngine.DrawAlignedLineTopDown(
                stream, pageHeightPt, pattern.EncodedText, xPt, widthPt, baselineY,
                fs, PdfFontFamily.Mono, foregroundHex, TextAlignment.Center);
        }
    }

    private static PdfBarcodePattern EncodeCode128(string payload)
    {
        var codes = new List<int>(payload.Length + 4) { 104 }; // Start B
        foreach (char ch in payload)
        {
            if (ch < 0x20 || ch > 0x7E)
                throw new ArgumentException($"Code 128 supports printable ASCII characters (0x20..0x7E); invalid character '{ch}'.", nameof(payload));
            codes.Add(ch - 32);
        }

        int checksum = codes[0];
        for (int i = 1; i < codes.Count; i++) checksum += codes[i] * i;
        codes.Add(checksum % 103);
        codes.Add(106); // Stop

        var bars = new List<bool>(codes.Count * 11 + 2);
        foreach (int c in codes)
        {
            foreach (char bit in Code128Patterns[c]) bars.Add(bit == '1');
        }
        return new PdfBarcodePattern(PdfBarcodeSymbology.Code128, payload, [.. bars]);
    }

    private static PdfBarcodePattern EncodeCode39(string payload)
    {
        string upper = payload.Trim().ToUpperInvariant();
        var bars = new List<bool>((upper.Length + 2) * 13);
        AppendCode39Char(bars, '*');
        foreach (char ch in upper)
        {
            if (ch == '*' || !Code39Patterns.ContainsKey(ch))
                throw new ArgumentException($"Unsupported Code 39 character '{ch}'.", nameof(payload));
            bars.Add(false);
            AppendCode39Char(bars, ch);
        }
        bars.Add(false);
        AppendCode39Char(bars, '*');
        return new PdfBarcodePattern(PdfBarcodeSymbology.Code39, upper, [.. bars]);
    }

    private static void AppendCode39Char(List<bool> bars, char ch)
    {
        foreach (char bit in Code39Patterns[ch]) bars.Add(bit == '1');
    }

    private static PdfBarcodePattern EncodeEan13(string payload)
    {
        string digits = payload.Trim();
        if (digits.Length is not (12 or 13))
            throw new ArgumentException("EAN-13 requires 12 or 13 numeric digits.", nameof(payload));
        foreach (char ch in digits)
        {
            if (ch is < '0' or > '9')
                throw new ArgumentException("EAN-13 payload must contain only ASCII digits 0..9.", nameof(payload));
        }

        int sum = 0;
        for (int i = 0; i < 12; i++) sum += (digits[i] - '0') * ((i & 1) == 0 ? 1 : 3);
        int check = (10 - (sum % 10)) % 10;
        string full13 = digits.Length == 12 ? digits + (char)('0' + check) : digits;
        if (digits.Length == 13 && (digits[12] - '0') != check)
            throw new ArgumentException($"EAN-13 check digit mismatch: expected {check}, found {digits[12]}.", nameof(payload));

        var bars = new List<bool>(95);
        AppendBitString(bars, "101");
        string parity = EanParity[full13[0] - '0'];
        for (int i = 1; i <= 6; i++)
        {
            int d = full13[i] - '0';
            AppendBitString(bars, parity[i - 1] == 'L' ? EanLeftL[d] : EanLeftG[d]);
        }
        AppendBitString(bars, "01010");
        for (int i = 7; i <= 12; i++)
            AppendBitString(bars, EanRightR[full13[i] - '0']);
        AppendBitString(bars, "101");
        return new PdfBarcodePattern(PdfBarcodeSymbology.Ean13, full13, [.. bars]);
    }

    private static void AppendBitString(List<bool> bars, string bits)
    {
        foreach (char ch in bits) bars.Add(ch == '1');
    }
}
