using System;

namespace Morion.Document.Pdf;

/// <summary>
/// Pure managed RC4 (KSA + PRGA) stream cipher for ISO 32000-1 PDF Standard Security Handler (V=1..4).
/// </summary>
internal static class PdfRc4Cipher
{
    public static byte[] Transform(ReadOnlySpan<byte> key, ReadOnlySpan<byte> input)
    {
        if (input.IsEmpty) return [];
        byte[] output = new byte[input.Length];
        Transform(key, input, output);
        return output;
    }

    public static void Transform(ReadOnlySpan<byte> key, ReadOnlySpan<byte> input, Span<byte> output)
    {
        if (key.IsEmpty) throw new ArgumentException("RC4 key cannot be empty.", nameof(key));
        if (output.Length < input.Length) throw new ArgumentException("Output buffer is smaller than input length.", nameof(output));
        if (input.IsEmpty) return;

        Span<byte> state = stackalloc byte[256];
        for (int i = 0; i < 256; i++) state[i] = (byte)i;

        int j = 0;
        for (int i = 0; i < 256; i++)
        {
            j = (j + state[i] + key[i % key.Length]) & 0xFF;
            (state[i], state[j]) = (state[j], state[i]);
        }

        int a = 0, b = 0;
        for (int k = 0; k < input.Length; k++)
        {
            a = (a + 1) & 0xFF;
            b = (b + state[a]) & 0xFF;
            (state[a], state[b]) = (state[b], state[a]);
            output[k] = (byte)(input[k] ^ state[(state[a] + state[b]) & 0xFF]);
        }
    }
}
