using System;
using System.Collections.Generic;

namespace Morion.Document.Pdf;

/// <summary>Target ISO 14289 PDF/UA universal accessibility conformance level.</summary>
public enum PdfUaConformanceLevel
{
    /// <summary>No explicit PDF/UA accessibility profile.</summary>
    None = 0,

    /// <summary>ISO 14289-1 PDF/UA-1 accessibility conformance.</summary>
    PdfUa1 = 1,

    /// <summary>ISO 14289-2 PDF/UA-2 accessibility conformance (PDF 2.0 + standard structure namespace).</summary>
    PdfUa2 = 2
}

/// <summary>ZUGFeRD / Factur-X 1.0 conformance profile declared in PDF/A-3 XMP extension metadata.</summary>
public enum PdfFacturXProfile
{
    /// <summary>Represents the minimum member.</summary>
    Minimum = 0,
    /// <summary>Represents the basic wl member.</summary>
    BasicWl = 1,
    /// <summary>Represents the basic member.</summary>
    Basic = 2,
    /// <summary>Represents the en16931 member.</summary>
    En16931 = 3,
    /// <summary>Represents the extended member.</summary>
    Extended = 4
}

/// <summary>Metadata describing an embedded Factur-X / ZUGFeRD electronic invoice XML attachment.</summary>
public sealed record PdfFacturXMetadata(
    string FileName,
    PdfFacturXProfile Profile,
    string DocumentType = "INVOICE",
    string Version = "1.0");

/// <summary>Semantic accessibility tag attached to a composable PDF layout subtree for Tagged PDF / PDF/UA-1.</summary>
public sealed record PdfSemanticTagSpec(
    string Role,
    string? AltText = null,
    string? ActualText = null,
    string? Language = null,
    bool IsArtifact = false,
    string? ArtifactType = null,
    bool IgnoreTagging = false);

/// <summary>Hierarchical structure element recorded during composable layout for PDF <c>/StructTreeRoot</c> emission.</summary>
internal sealed class PdfStructureNode
{
    public PdfStructureNode(
        string role,
        PdfStructureNode? parent,
        int? pageIndex = null,
        int? mcid = null,
        string? altText = null,
        string? actualText = null,
        string? language = null)
    {
        Role = role;
        Parent = parent;
        PageIndex = pageIndex;
        Mcid = mcid;
        AltText = altText;
        ActualText = actualText;
        Language = language;
    }

    public string Role { get; }
    public PdfStructureNode? Parent { get; }
    public int? PageIndex { get; internal set; }
    public int? Mcid { get; internal set; }
    public string? AltText { get; internal set; }
    public string? ActualText { get; internal set; }
    public string? Language { get; }
    public List<PdfStructureNode> Children { get; } = [];
}

/// <summary>Downsampling and compression policy applied when embedding raster images into PDF objects.</summary>
public sealed record PdfImageCompressionOptions(
    double? TargetDpi = null,
    int MaxImageDimensionPx = 4096,
    bool StripMetadata = true);
