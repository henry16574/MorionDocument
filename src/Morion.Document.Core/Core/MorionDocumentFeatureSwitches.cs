using System;
using System.Diagnostics.CodeAnalysis;

namespace Morion.Document;

/// <summary>
/// Centralized zero-static-constructor NativeAOT feature switch registry for <c>Morion.Document</c>,
/// enabling unused OOXML or PDF converter subsystems to be completely trimmed by ILC.
/// </summary>
public static class MorionDocumentFeatureSwitches
{
    /// <summary>Feature switch name controlling Word conversion and validation paths.</summary>
    public const string EnableWordSwitch = "Morion.Document.EnableWord";

    /// <summary>Feature switch name controlling Excel spreadsheet conversion and validation paths.</summary>
    public const string EnableSpreadsheetSwitch = "Morion.Document.EnableSpreadsheet";

    /// <summary>Feature switch name controlling PowerPoint conversion and validation paths.</summary>
    public const string EnablePresentationSwitch = "Morion.Document.EnablePresentation";

    /// <summary>Feature switch name controlling PDF-to-C# fluent builder export.</summary>
    public const string EnablePdfCSharpExportSwitch = "Morion.Document.EnablePdfCSharpExport";

    /// <summary>Gets whether Word (<c>.docx</c> / <c>.dotx</c>) conversion and validation paths are enabled (default <c>true</c>).</summary>
    [FeatureSwitchDefinition(EnableWordSwitch)]
    public static bool EnableWord
        => !AppContext.TryGetSwitch(EnableWordSwitch, out bool enabled) || enabled;

    /// <summary>Gets whether Excel (<c>.xlsx</c> / <c>.xltx</c>) conversion and validation paths are enabled (default <c>true</c>).</summary>
    [FeatureSwitchDefinition(EnableSpreadsheetSwitch)]
    public static bool EnableSpreadsheet
        => !AppContext.TryGetSwitch(EnableSpreadsheetSwitch, out bool enabled) || enabled;

    /// <summary>Gets whether PowerPoint (<c>.pptx</c> / <c>.potx</c> / <c>.ppsx</c> / <c>.sldx</c>) conversion and validation paths are enabled (default <c>true</c>).</summary>
    [FeatureSwitchDefinition(EnablePresentationSwitch)]
    public static bool EnablePresentation
        => !AppContext.TryGetSwitch(EnablePresentationSwitch, out bool enabled) || enabled;

    /// <summary>Gets whether PDF-to-C# fluent builder export is enabled (default <c>true</c>).</summary>
    [FeatureSwitchDefinition(EnablePdfCSharpExportSwitch)]
    public static bool EnablePdfCSharpExport
        => !AppContext.TryGetSwitch(EnablePdfCSharpExportSwitch, out bool enabled) || enabled;
}
