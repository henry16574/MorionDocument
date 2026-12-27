using System;
using System.Collections.Generic;
using System.IO;
using Morion.Document.Word;

namespace Morion.Document;

public static partial class MorionDocument
{
    /// <summary>
    /// Reads all Structured Document Tag content controls (<c>w:sdt</c>) from an in-memory Word document.
    /// </summary>
    public static IReadOnlyList<WordReadContentControl> ReadWordContentControls(byte[] docxBytes) =>
        MorionWord.ReadContentControls(docxBytes);

    /// <summary>
    /// Reads all Structured Document Tag content controls (<c>w:sdt</c>) from a Word document file on disk.
    /// </summary>
    public static IReadOnlyList<WordReadContentControl> ReadWordContentControls(string docxPath) =>
        MorionWord.ReadContentControls(docxPath);

    /// <summary>
    /// Updates a Word content control matching <paramref name="tagOrAlias"/> and returns the updated package bytes.
    /// </summary>
    public static byte[] UpdateWordContentControl(byte[] docxBytes, string tagOrAlias, string value) =>
        MorionWord.UpdateContentControl(docxBytes, tagOrAlias, value);

    /// <summary>
    /// Reads all parsed document sections (<c>w:sectPr</c>) in document order from an in-memory Word document.
    /// </summary>
    public static IReadOnlyList<WordReadSection> ReadWordSections(byte[] docxBytes) =>
        MorionWord.ReadSections(docxBytes);

    /// <summary>
    /// Reads all parsed document sections (<c>w:sectPr</c>) in document order from a Word document file on disk.
    /// </summary>
    public static IReadOnlyList<WordReadSection> ReadWordSections(string docxPath) =>
        MorionWord.ReadSections(docxPath);

    /// <summary>
    /// Reads all footnotes from <c>word/footnotes.xml</c> of an in-memory Word document.
    /// </summary>
    public static IReadOnlyList<WordReadFootnote> ReadWordFootnotes(byte[] docxBytes) =>
        MorionWord.ReadFootnotes(docxBytes);

    /// <summary>
    /// Reads all endnotes from <c>word/endnotes.xml</c> of an in-memory Word document.
    /// </summary>
    public static IReadOnlyList<WordReadEndnote> ReadWordEndnotes(byte[] docxBytes) =>
        MorionWord.ReadEndnotes(docxBytes);

    /// <summary>
    /// Reads all endnotes from <c>word/endnotes.xml</c> of a Word document stream.
    /// </summary>
    public static IReadOnlyList<WordReadEndnote> ReadWordEndnotes(Stream docxStream) =>
        MorionWord.ReadEndnotes(docxStream);

    /// <summary>
    /// Reads typed custom file properties (<c>docProps/custom.xml</c>) from an in-memory Word document.
    /// </summary>
    public static IReadOnlyList<DocumentCustomProperty> ReadWordCustomProperties(byte[] docxBytes) =>
        MorionWord.ReadCustomProperties(docxBytes);

    /// <summary>
    /// Reads extended application properties (<c>docProps/app.xml</c>) from an in-memory Word document.
    /// </summary>
    public static DocumentExtendedProperties? ReadWordExtendedProperties(byte[] docxBytes) =>
        MorionWord.ReadExtendedProperties(docxBytes);

    /// <summary>
    /// Reads modern threaded comments (<c>comments.xml</c> + <c>commentsExtended.xml</c> + <c>commentsIds.xml</c> + <c>commentsExtensible.xml</c>) from an in-memory Word document.
    /// </summary>
    public static IReadOnlyList<WordReadThreadedCommentInfo> ReadWordThreadedComments(byte[] docxBytes) =>
        MorionWord.ReadThreadedComments(docxBytes);

    /// <summary>
    /// Appends a threaded reply to <paramref name="parentCommentId"/> in an in-memory Word document and returns the updated bytes.
    /// </summary>
    public static byte[] ReplyToWordComment(
        byte[] docxBytes,
        int parentCommentId,
        string author,
        string text,
        string? userId = null) =>
        MorionWord.ReplyToComment(docxBytes, parentCommentId, author, text, userId);

    /// <summary>
    /// Marks a Word comment thread as resolved or reopened and returns the updated document bytes.
    /// </summary>
    public static byte[] ResolveWordComment(byte[] docxBytes, int commentId, bool resolved = true) =>
        MorionWord.ResolveComment(docxBytes, commentId, resolved);

    /// <summary>
    /// Reads all SmartArt diagrams (<c>word/diagrams/*</c>) embedded in an in-memory Word document.
    /// </summary>
    public static IReadOnlyList<WordReadSmartArtDiagram> ReadWordSmartArtDiagrams(byte[] docxBytes) =>
        MorionWord.ReadSmartArtDiagrams(docxBytes);

    /// <summary>
    /// Reads all native DrawingML charts (<c>word/charts/chartN.xml</c>) embedded in an in-memory Word document.
    /// </summary>
    public static IReadOnlyList<WordReadChart> ReadWordCharts(byte[] docxBytes) =>
        MorionWord.ReadCharts(docxBytes);

    /// <summary>
    /// Reads all Office 2016+ Extended Charts (<c>word/charts/chartExN.xml</c>) embedded in an in-memory Word document.
    /// </summary>
    public static IReadOnlyList<WordReadExtendedChart> ReadWordExtendedCharts(byte[] docxBytes) =>
        MorionWord.ReadExtendedCharts(docxBytes);

    /// <summary>
    /// Reads comprehensive document settings from <c>word/settings.xml</c> of an in-memory Word document.
    /// </summary>
    public static WordReadDocumentSettings? ReadWordDocumentSettings(byte[] docxBytes) =>
        MorionWord.ReadDocumentSettings(docxBytes);

    /// <summary>
    /// Updates the text of a SmartArt node inside an in-memory Word document and returns the updated package bytes.
    /// </summary>
    public static byte[] UpdateWordSmartArtNodeText(byte[] docxBytes, int nodeIndex, string newText, int diagramIndex = 0) =>
        MorionWord.UpdateSmartArtNodeText(docxBytes, nodeIndex, newText, diagramIndex);
}
