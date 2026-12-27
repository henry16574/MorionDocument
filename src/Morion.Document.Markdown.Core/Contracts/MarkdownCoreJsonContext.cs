using System.Text.Json.Serialization;
using Morion.Document.Markdown.Core.Mermaid;
using Morion.Document.Markdown.Core.Mermaid.Layout;

namespace Morion.Document.Markdown.Core.Contracts;

/// <summary>
/// <c>Morion.Document.Markdown.Core</c> 專屬 System.Text.Json Source Generator 序列化上下文（100% NativeAOT 零反射）。
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(MarkdownParseOptions))]
[JsonSerializable(typeof(MarkdownHtmlRenderOptions))]
[JsonSerializable(typeof(MermaidLayoutOptions))]
[JsonSerializable(typeof(MermaidDiagramDocument))]
[JsonSerializable(typeof(MermaidLayoutDiagram))]
public sealed partial class MarkdownCoreJsonContext : JsonSerializerContext;
