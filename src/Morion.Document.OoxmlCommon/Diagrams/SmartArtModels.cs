using System.Collections.Generic;

namespace Morion.Document.Diagrams;

/// <summary>
/// Identifies a built-in DrawingML SmartArt (<c>dgm:*</c>) diagram layout template.
/// </summary>
public enum SmartArtLayoutKind
{
    /// <summary>Left-to-right sequential process flow with directional arrows.</summary>
    BasicProcess,

    /// <summary>Circular cycle of sequential stages arranged around a ring.</summary>
    BasicCycle,

    /// <summary>Top-down multi-level hierarchy supporting nested child nodes.</summary>
    Hierarchy,

    /// <summary>Multi-column grid of equal-weight block items.</summary>
    BasicBlockList,

    /// <summary>Interconnected concept blocks joined by bidirectional relationship connectors.</summary>
    BasicRelationship
}

/// <summary>
/// Represents a logical node in a SmartArt diagram, optionally containing nested child nodes.
/// </summary>
/// <param name="Id">The logical identifier of the node.</param>
/// <param name="Text">The display text rendered inside the node.</param>
/// <param name="Children">Optional nested child nodes (primarily used by <see cref="SmartArtLayoutKind.Hierarchy"/>).</param>
public sealed record SmartArtNode(
    string Id,
    string Text,
    IReadOnlyList<SmartArtNode>? Children = null);

/// <summary>
/// Represents the authoring model for a cross-format OOXML SmartArt diagram.
/// </summary>
public sealed class SmartArtDiagramModel
{
    /// <summary>Gets or sets the SmartArt layout template.</summary>
    public SmartArtLayoutKind Layout { get; set; } = SmartArtLayoutKind.BasicProcess;

    /// <summary>
    /// Gets or sets the optional 6-digit RGB accent color hex code (with or without leading <c>#</c>),
    /// e.g. <c>"0F6CBD"</c> or <c>"#2B579A"</c>.
    /// </summary>
    public string? AccentColorHex { get; set; }

    /// <summary>Gets the mutable collection of top-level SmartArt nodes.</summary>
    public List<SmartArtNode> Nodes { get; } = [];
}

/// <summary>
/// Holds the five serialized OOXML XML parts that compose a complete SmartArt diagram package.
/// </summary>
/// <param name="DataXml">The <c>dgm:dataModel</c> XML part (<c>diagrams/data*.xml</c>).</param>
/// <param name="LayoutXml">The <c>dgm:layoutDef</c> XML part (<c>diagrams/layout*.xml</c>).</param>
/// <param name="ColorsXml">The <c>dgm:colorsDef</c> XML part (<c>diagrams/colors*.xml</c>).</param>
/// <param name="QuickStyleXml">The <c>dgm:styleDef</c> XML part (<c>diagrams/quickStyle*.xml</c>).</param>
/// <param name="DrawingXml">The <c>dsp:drawing</c> fallback layout XML part (<c>diagrams/drawing*.xml</c>).</param>
public sealed record SmartArtPackageParts(
    string DataXml,
    string LayoutXml,
    string ColorsXml,
    string QuickStyleXml,
    string DrawingXml);

/// <summary>
/// Represents a complete SmartArt diagram recovered from its constituent OOXML parts
/// (<c>dgm:dataModel</c>, <c>dgm:layoutDef</c>, <c>dgm:colorsDef</c>, and <c>dsp:drawing</c>).
/// </summary>
/// <param name="Layout">The recovered <see cref="SmartArtLayoutKind"/> template.</param>
/// <param name="AccentColorHex">The normalized 6-digit RGB accent color hex code recovered from <c>dgm:colorsDef</c>, or <see langword="null"/> if absent.</param>
/// <param name="Nodes">The hierarchical top-level SmartArt nodes parsed from <c>dgm:dataModel</c>.</param>
/// <param name="PlainTextLines">All non-empty plain-text lines extracted in pre-order traversal.</param>
/// <param name="FallbackShapeCount">The count of fallback DrawingML shapes (<c>dsp:sp</c>) inside <c>dsp:drawing</c>, or <c>0</c> if omitted.</param>
public sealed record SmartArtReadDiagram(
    SmartArtLayoutKind Layout,
    string? AccentColorHex,
    IReadOnlyList<SmartArtNode> Nodes,
    IReadOnlyList<string> PlainTextLines,
    int FallbackShapeCount);
