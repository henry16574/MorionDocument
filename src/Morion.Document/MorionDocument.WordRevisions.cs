using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Morion.Document.Word;

namespace Morion.Document;

public static partial class MorionDocument
{
    /// <summary>
    /// Reads all native OOXML WordprocessingML tracked change revisions (<c>&lt;w:ins&gt;</c> and
    /// <c>&lt;w:del&gt;</c>) in document order from an in-memory Word document (<c>.docx</c>, <c>.dotx</c>, or Flat OPC XML).
    /// </summary>
    public static IReadOnlyList<WordTrackedRevision> ReadWordRevisions(byte[] docxBytes) =>
        MorionWord.ReadRevisions(docxBytes);

    /// <summary>
    /// Reads all native OOXML WordprocessingML tracked change revisions (<c>&lt;w:ins&gt;</c> and
    /// <c>&lt;w:del&gt;</c>) in document order from a Word file on disk.
    /// </summary>
    public static IReadOnlyList<WordTrackedRevision> ReadWordRevisions(string docxPath) =>
        MorionWord.ReadRevisions(docxPath);

    /// <summary>
    /// Asynchronously reads all native OOXML WordprocessingML tracked revisions from an in-memory Word document.
    /// </summary>
    public static Task<IReadOnlyList<WordTrackedRevision>> ReadWordRevisionsAsync(
        byte[] docxBytes,
        CancellationToken cancellationToken = default) =>
        MorionWord.ReadRevisionsAsync(docxBytes, cancellationToken);

    /// <summary>
    /// Records a tracked paragraph edit on body paragraph <paramref name="paragraphIndex"/> by emitting valid
    /// ECMA-376 <c>&lt;w:del&gt;</c> and <c>&lt;w:ins&gt;</c> revision elements with deterministic unique <c>w:id</c>s
    /// and enabling <c>&lt;w:trackRevisions/&gt;</c> in <c>word/settings.xml</c>.
    /// </summary>
    public static byte[] RecordWordTrackedParagraphChange(
        byte[] docxBytes,
        int paragraphIndex,
        string newText,
        string author,
        DateTimeOffset timestampUtc) =>
        MorionWord.RecordTrackedParagraphChange(docxBytes, paragraphIndex, newText, author, timestampUtc);

    /// <summary>
    /// Asynchronously records a tracked paragraph edit emitting valid OOXML <c>&lt;w:del&gt;</c> and <c>&lt;w:ins&gt;</c> elements.
    /// </summary>
    public static Task<byte[]> RecordWordTrackedParagraphChangeAsync(
        byte[] docxBytes,
        int paragraphIndex,
        string newText,
        string author,
        DateTimeOffset timestampUtc,
        CancellationToken cancellationToken = default) =>
        MorionWord.RecordTrackedParagraphChangeAsync(docxBytes, paragraphIndex, newText, author, timestampUtc, cancellationToken);

    /// <summary>
    /// Applies granular accept/reject decisions to tracked <c>&lt;w:ins&gt;</c> and <c>&lt;w:del&gt;</c> revisions
    /// matching each <see cref="WordRevisionDecision.RevisionId"/> while leaving undecided revisions intact.
    /// </summary>
    public static byte[] ApplyWordRevisionDecisions(
        byte[] docxBytes,
        IReadOnlyList<WordRevisionDecision> decisions) =>
        MorionWord.ApplyRevisionDecisions(docxBytes, decisions);

    /// <summary>
    /// Asynchronously applies granular accept/reject decisions to tracked Word revisions.
    /// </summary>
    public static Task<byte[]> ApplyWordRevisionDecisionsAsync(
        byte[] docxBytes,
        IReadOnlyList<WordRevisionDecision> decisions,
        CancellationToken cancellationToken = default) =>
        MorionWord.ApplyRevisionDecisionsAsync(docxBytes, decisions, cancellationToken);

    /// <summary>
    /// Accepts all tracked insertions (unwrapping child runs) and deletions (removing deleted elements) in a Word document.
    /// </summary>
    public static byte[] AcceptAllWordRevisions(byte[] docxBytes) =>
        MorionWord.AcceptAllRevisions(docxBytes);

    /// <summary>
    /// Asynchronously accepts all tracked revisions in a Word document.
    /// </summary>
    public static Task<byte[]> AcceptAllWordRevisionsAsync(
        byte[] docxBytes,
        CancellationToken cancellationToken = default) =>
        MorionWord.AcceptAllRevisionsAsync(docxBytes, cancellationToken);

    /// <summary>
    /// Rejects all tracked insertions (removing inserted elements) and deletions (restoring <c>&lt;w:delText&gt;</c> back to <c>&lt;w:t&gt;</c> runs).
    /// </summary>
    public static byte[] RejectAllWordRevisions(byte[] docxBytes) =>
        MorionWord.RejectAllRevisions(docxBytes);

    /// <summary>
    /// Asynchronously rejects all tracked revisions in a Word document.
    /// </summary>
    public static Task<byte[]> RejectAllWordRevisionsAsync(
        byte[] docxBytes,
        CancellationToken cancellationToken = default) =>
        MorionWord.RejectAllRevisionsAsync(docxBytes, cancellationToken);
}
