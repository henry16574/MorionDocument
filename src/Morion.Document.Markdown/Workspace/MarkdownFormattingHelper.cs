using System;

namespace Morion.Document.Markdown.Workspace;

/// <summary>
/// 提供 Markdown 編輯器工具列使用的無損純文字格式化插入與切換輔助方法。
/// </summary>
public static class MarkdownFormattingHelper
{
    /// <summary>在選取文字兩側包裹成對標記（如 <c>**</c>、<c>*</c>、<c>~~</c>、<c>`</c> 或 <c>$</c>），若已包裹則取消。</summary>
    public static (string UpdatedText, int NewSelectionStart, int NewSelectionLength) ToggleInlineWrap(
        string sourceText,
        int selectionStart,
        int selectionLength,
        string marker,
        string placeholderText)
    {
        sourceText ??= string.Empty;
        placeholderText ??= string.Empty;
        ArgumentException.ThrowIfNullOrEmpty(marker);
        int start = Math.Clamp(selectionStart, 0, sourceText.Length);
        int len = Math.Clamp(selectionLength, 0, sourceText.Length - start);

        if (len == 0)
        {
            if (start >= marker.Length &&
                start + marker.Length <= sourceText.Length &&
                sourceText.AsSpan(start - marker.Length, marker.Length).SequenceEqual(marker) &&
                sourceText.AsSpan(start, marker.Length).SequenceEqual(marker))
            {
                string removedEmpty = string.Concat(sourceText.AsSpan(0, start - marker.Length), sourceText.AsSpan(start + marker.Length));
                return (removedEmpty, start - marker.Length, 0);
            }

            string inserted = $"{marker}{placeholderText}{marker}";
            string result = sourceText.Insert(start, inserted);
            return (result, start + marker.Length, placeholderText.Length);
        }

        string selected = sourceText.Substring(start, len);
        if (selected.StartsWith(marker, StringComparison.Ordinal) &&
            selected.EndsWith(marker, StringComparison.Ordinal) &&
            selected.Length >= marker.Length * 2)
        {
            string unwrapped = selected.Substring(marker.Length, selected.Length - (marker.Length * 2));
            string result = string.Concat(sourceText.AsSpan(0, start), unwrapped, sourceText.AsSpan(start + len));
            return (result, start, unwrapped.Length);
        }

        if (start >= marker.Length &&
            start + len + marker.Length <= sourceText.Length &&
            sourceText.AsSpan(start - marker.Length, marker.Length).SequenceEqual(marker) &&
            sourceText.AsSpan(start + len, marker.Length).SequenceEqual(marker))
        {
            string result = string.Concat(
                sourceText.AsSpan(0, start - marker.Length),
                selected,
                sourceText.AsSpan(start + len + marker.Length));
            return (result, start - marker.Length, selected.Length);
        }

        string wrapped = $"{marker}{selected}{marker}";
        string next = string.Concat(sourceText.AsSpan(0, start), wrapped, sourceText.AsSpan(start + len));
        return (next, start + marker.Length, selected.Length);
    }

    /// <summary>將目前游標所在行設定或切換為指定階層的 ATX 標題（<c>#</c>–<c>######</c>）。</summary>
    public static (string UpdatedText, int NewCaretOffset) ToggleHeadingAtLine(
        string sourceText,
        int caretOffset,
        int level)
    {
        sourceText ??= string.Empty;
        int clampedLevel = Math.Clamp(level, 1, 6);
        int pos = Math.Clamp(caretOffset, 0, sourceText.Length);
        if (pos > 0 && pos < sourceText.Length && sourceText[pos] == '\n' && sourceText[pos - 1] == '\r')
        {
            pos--;
        }

        int lineStart = pos > 0 ? sourceText.LastIndexOfAny(['\r', '\n'], pos - 1) + 1 : 0;
        int lineEnd = sourceText.IndexOfAny(['\r', '\n'], pos);
        if (lineEnd < 0) lineEnd = sourceText.Length;
        int contentEnd = lineEnd;

        string line = sourceText.Substring(lineStart, contentEnd - lineStart);
        string prefix = new('#', clampedLevel);

        int existingHashes = 0;
        while (existingHashes < line.Length && line[existingHashes] == '#') existingHashes++;
        bool isExistingHeading = existingHashes is >= 1 and <= 6
            && (existingHashes == line.Length || line[existingHashes] == ' ');
        string stripped = isExistingHeading
            ? (existingHashes < line.Length ? line[(existingHashes + 1)..] : string.Empty)
            : line;

        string newLine = (isExistingHeading && existingHashes == clampedLevel) ? stripped : $"{prefix} {stripped}";
        string updated = string.Concat(sourceText.AsSpan(0, lineStart), newLine, sourceText.AsSpan(contentEnd));
        return (updated, lineStart + newLine.Length);
    }

    /// <summary>在目前位置或下一行插入指定的 Markdown 範本區塊（表格、Mermaid、LaTeX 數學、Alert 或清單）。</summary>
    public static (string UpdatedText, int NewCaretOffset) InsertSnippetAt(
        string sourceText,
        int caretOffset,
        string snippet)
    {
        sourceText ??= string.Empty;
        snippet ??= string.Empty;
        int pos = Math.Clamp(caretOffset, 0, sourceText.Length);
        if (pos > 0 && pos < sourceText.Length && sourceText[pos] == '\n' && sourceText[pos - 1] == '\r')
        {
            pos++;
        }

        bool needsLeadingNewline = pos > 0 && sourceText[pos - 1] != '\n';
        string payload = (needsLeadingNewline ? "\n\n" : string.Empty) + snippet + "\n";
        string updated = sourceText.Insert(pos, payload);
        return (updated, pos + payload.Length);
    }
}
