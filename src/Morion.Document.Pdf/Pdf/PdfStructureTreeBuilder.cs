using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Morion.Document.Pdf;

/// <summary>
/// Builds and serializes ISO 32000-1 / ISO 14289-1 (PDF/UA-1) Tagged PDF <c>/StructTreeRoot</c>,
/// <c>/StructElem</c> hierarchy, and <c>/ParentTree</c> cross-page marked-content mappings.
/// </summary>
internal sealed class PdfStructureTreeBuilder
{
    private readonly Dictionary<int, int> _nextMcidByPage = [];
    private readonly Dictionary<int, List<(int Mcid, PdfStructureNode Node)>> _mcidNodesByPage = [];
    private readonly Dictionary<PdfStructureNode, string> _languageOverrides = new(ReferenceEqualityComparer.Instance);
    private readonly Stack<PdfStructureNode> _stack = new();
    private bool _closed;

    public PdfStructureTreeBuilder()
    {
        RootDocumentNode = new PdfStructureNode("Document", parent: null);
        _stack.Push(RootDocumentNode);
    }

    public PdfStructureNode RootDocumentNode { get; }
    public bool HasEntries => RootDocumentNode.Children.Count > 0;

    public PdfStructureNode PushElement(
        string role,
        string? altText = null,
        string? actualText = null,
        string? language = null,
        int? pageIndex = null)
    {
        PdfStructureNode parent = _stack.Peek();
        var node = new PdfStructureNode(role, parent, pageIndex, mcid: null, altText, actualText, language);
        parent.Children.Add(node);
        _stack.Push(node);
        return node;
    }

    public void PopElement()
    {
        if (_stack.Count > 1)
            _stack.Pop();
    }

    public int BeginLeafMcid(
        StringBuilder stream,
        int pageIndex,
        string role,
        string? altText = null,
        string? actualText = null,
        string? language = null)
    {
        int mcid = _nextMcidByPage.TryGetValue(pageIndex, out int next) ? next : 0;
        _nextMcidByPage[pageIndex] = mcid + 1;

        PdfStructureNode parent = _stack.Peek();
        PdfStructureNode targetNode;
        if (!parent.Mcid.HasValue && parent.Children.Count == 0 && IsDirectLeafRole(parent.Role) && parent != RootDocumentNode)
        {
            targetNode = parent;
            parent.Mcid = mcid;
            parent.PageIndex = pageIndex;
            if (string.IsNullOrEmpty(parent.AltText) && !string.IsNullOrEmpty(altText)) parent.AltText = altText;
            if (string.IsNullOrEmpty(parent.ActualText) && !string.IsNullOrEmpty(actualText)) parent.ActualText = actualText;
            if (string.IsNullOrEmpty(parent.Language) &&
                !_languageOverrides.ContainsKey(parent) &&
                !string.IsNullOrEmpty(language))
            {
                _languageOverrides[parent] = language;
            }
        }
        else
        {
            string effectiveRole = IsDirectLeafRole(parent.Role) ? "Span" : role;
            targetNode = new PdfStructureNode(effectiveRole, parent, pageIndex, mcid, altText, actualText, language);
            parent.Children.Add(targetNode);
        }

        if (!_mcidNodesByPage.TryGetValue(pageIndex, out List<(int, PdfStructureNode)>? pageList))
        {
            pageList = [];
            _mcidNodesByPage[pageIndex] = pageList;
        }
        pageList.Add((mcid, targetNode));

        stream.Append('/').Append(SanitizeRole(targetNode.Role)).Append(" << /MCID ")
              .Append(mcid.ToString(CultureInfo.InvariantCulture)).Append(" >> BDC\n");
        return mcid;
    }

    private static bool IsDirectLeafRole(string role) => role switch
    {
        "H1" or "H2" or "H3" or "H4" or "H5" or "H6" or "P" or "Figure" or "Caption" or "Span" or "Quote" or "Code" or "TH" or "TD" => true,
        _ => false
    };

    public static void EndMarkedContent(StringBuilder stream) => stream.Append("EMC\n");

    public static void BeginArtifact(StringBuilder stream, string? artifactType = null)
    {
        if (string.IsNullOrWhiteSpace(artifactType))
            stream.Append("/Artifact BMC\n");
        else
            stream.Append("/Artifact << /Type /").Append(SanitizeRole(artifactType)).Append(" >> BDC\n");
    }

    /// <summary>Emits the <c>/StructTreeRoot</c>, optional PDF 2.0 <c>/Namespaces</c>, <c>/ParentTree</c>, and all <c>/StructElem</c> objects.</summary>
    public int? EmitObjects(
        IReadOnlyList<int> pageObjectIds,
        SortedDictionary<int, byte[]> objects,
        ref int nextId,
        bool usePdf20Namespace = false)
    {
        if (_closed || pageObjectIds.Count == 0)
            return null;
        _closed = true;

        if (RootDocumentNode.Children.Count == 0)
        {
            // Minimal valid Document struct elem for empty tagged documents
            RootDocumentNode.Children.Add(new PdfStructureNode("P", RootDocumentNode, pageIndex: 0));
        }

        int structTreeRootId = nextId++;
        int? namespaceObjId = null;
        if (usePdf20Namespace)
        {
            namespaceObjId = nextId++;
            objects[namespaceObjId.Value] = PdfWriterEngine.AsciiBytes(
                "<< /Type /Namespace /NS (http://iso.org/pdf2/ssn) >>");
        }

        var nodeObjectIds = new Dictionary<PdfStructureNode, int>();
        AllocateIdsRecursive(RootDocumentNode, nodeObjectIds, ref nextId);

        int parentTreeId = nextId++;
        var parentTreeNums = new StringBuilder();
        var sortedPages = new List<int>(_mcidNodesByPage.Keys);
        sortedPages.Sort();
        foreach (int pageIdx in sortedPages)
        {
            if (pageIdx < 0 || pageIdx >= pageObjectIds.Count) continue;
            parentTreeNums.Append(pageIdx.ToString(CultureInfo.InvariantCulture)).Append(" [ ");
            foreach (var (_, leaf) in _mcidNodesByPage[pageIdx])
            {
                if (nodeObjectIds.TryGetValue(leaf, out int elemObjId))
                    parentTreeNums.Append(elemObjId.ToString(CultureInfo.InvariantCulture)).Append(" 0 R ");
            }
            parentTreeNums.Append("] ");
        }
        objects[parentTreeId] = PdfWriterEngine.AsciiBytes(
            string.Create(CultureInfo.InvariantCulture, $"<< /Nums [ {parentTreeNums}] >>"));

        EmitNodeRecursive(RootDocumentNode, structTreeRootId, namespaceObjId, nodeObjectIds, pageObjectIds, _languageOverrides, objects);

        int docObjId = nodeObjectIds[RootDocumentNode];
        string nsEntry = namespaceObjId.HasValue
            ? string.Create(CultureInfo.InvariantCulture, $" /Namespaces [ {namespaceObjId.Value} 0 R ]")
            : string.Empty;
        objects[structTreeRootId] = PdfWriterEngine.AsciiBytes(string.Create(
            CultureInfo.InvariantCulture,
            $"<< /Type /StructTreeRoot /K [ {docObjId} 0 R ] /ParentTree {parentTreeId} 0 R /ParentTreeNextKey {Math.Max(1, pageObjectIds.Count)}{nsEntry} >>"));

        return structTreeRootId;
    }

    private static void AllocateIdsRecursive(PdfStructureNode node, Dictionary<PdfStructureNode, int> ids, ref int nextId)
    {
        ids[node] = nextId++;
        for (int i = 0; i < node.Children.Count; i++)
            AllocateIdsRecursive(node.Children[i], ids, ref nextId);
    }

    private static void EmitNodeRecursive(
        PdfStructureNode node,
        int structTreeRootId,
        int? namespaceObjId,
        Dictionary<PdfStructureNode, int> ids,
        IReadOnlyList<int> pageObjectIds,
        Dictionary<PdfStructureNode, string> languageOverrides,
        SortedDictionary<int, byte[]> objects)
    {
        int selfId = ids[node];
        int parentId = node.Parent is not null ? ids[node.Parent] : structTreeRootId;
        var sb = new StringBuilder();
        sb.Append("<< /Type /StructElem /S /").Append(SanitizeRole(node.Role))
          .Append(CultureInfo.InvariantCulture, $" /P {parentId} 0 R");

        if (namespaceObjId.HasValue)
            sb.Append(CultureInfo.InvariantCulture, $" /NS {namespaceObjId.Value} 0 R");

        int? pgIdx = node.PageIndex ?? FindFirstPageIndex(node);
        if (pgIdx.HasValue && pgIdx.Value >= 0 && pgIdx.Value < pageObjectIds.Count)
            sb.Append(CultureInfo.InvariantCulture, $" /Pg {pageObjectIds[pgIdx.Value]} 0 R");

        if (!string.IsNullOrEmpty(node.AltText))
            sb.Append(" /Alt ").Append(PdfWriterEngine.FormatPdfLiteralString(node.AltText));
        if (!string.IsNullOrEmpty(node.ActualText))
            sb.Append(" /ActualText ").Append(PdfWriterEngine.FormatPdfLiteralString(node.ActualText));
        string? effectiveLang = !string.IsNullOrEmpty(node.Language)
            ? node.Language
            : (languageOverrides.TryGetValue(node, out string? langOverride) ? langOverride : null);
        if (!string.IsNullOrEmpty(effectiveLang))
            sb.Append(" /Lang ").Append(PdfWriterEngine.FormatPdfLiteralString(effectiveLang));

        if (node.Children.Count > 0)
        {
            sb.Append(" /K [ ");
            if (node.Mcid.HasValue)
                sb.Append(node.Mcid.Value.ToString(CultureInfo.InvariantCulture)).Append(' ');
            for (int i = 0; i < node.Children.Count; i++)
                sb.Append(ids[node.Children[i]].ToString(CultureInfo.InvariantCulture)).Append(" 0 R ");
            sb.Append(']');
        }
        else if (node.Mcid.HasValue)
        {
            sb.Append(CultureInfo.InvariantCulture, $" /K {node.Mcid.Value}");
        }

        sb.Append(" >>");
        objects[selfId] = PdfWriterEngine.AsciiBytes(sb.ToString());

        for (int i = 0; i < node.Children.Count; i++)
            EmitNodeRecursive(node.Children[i], structTreeRootId, namespaceObjId, ids, pageObjectIds, languageOverrides, objects);
    }

    private static int? FindFirstPageIndex(PdfStructureNode node)
    {
        if (node.PageIndex.HasValue) return node.PageIndex;
        for (int i = 0; i < node.Children.Count; i++)
        {
            int? childPage = FindFirstPageIndex(node.Children[i]);
            if (childPage.HasValue) return childPage;
        }
        return null;
    }

    private static string SanitizeRole(string role)
    {
        if (string.IsNullOrWhiteSpace(role)) return "P";
        var sb = new StringBuilder(role.Length);
        foreach (char c in role)
        {
            if (char.IsLetterOrDigit(c) || c == '_') sb.Append(c);
        }
        return sb.Length > 0 ? sb.ToString() : "P";
    }
}
