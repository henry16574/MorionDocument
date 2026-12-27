using System.Collections.Generic;

namespace Morion.Document;

/// <summary>
/// Severity level for an OOXML structural validation finding.
/// </summary>
public enum OoxmlValidationSeverity
{
    /// <summary>Represents the warning member.</summary>
    Warning = 0,
    /// <summary>Represents the error member.</summary>
    Error = 1
}

/// <summary>
/// A single structural validation finding within an OOXML package.
/// </summary>
public sealed record OoxmlValidationIssue(
    OoxmlValidationSeverity Severity,
    string PartPath,
    string Code,
    string Message);

/// <summary>
/// Structural and OPC validation summary for an OOXML package.
/// </summary>
public sealed class OoxmlValidationReport
{
    /// <summary>Initializes a new instance of <see cref="OoxmlValidationReport"/>.</summary>
    public OoxmlValidationReport(
        OoxmlDocumentKind detectedKind,
        IReadOnlyList<OoxmlValidationIssue> issues,
        IReadOnlyList<string> partNames)
    {
        DetectedKind = detectedKind;
        Issues = issues;
        PartNames = partNames;
    }

    /// <summary>Gets or sets the detected kind.</summary>
    public OoxmlDocumentKind DetectedKind { get; }
    /// <summary>Gets or sets the issues.</summary>
    public IReadOnlyList<OoxmlValidationIssue> Issues { get; }
    /// <summary>Gets or sets the part names.</summary>
    public IReadOnlyList<string> PartNames { get; }

    /// <summary>Gets or configures is valid.</summary>
    public bool IsValid
    {
        get
        {
            foreach (OoxmlValidationIssue issue in Issues)
            {
                if (issue.Severity == OoxmlValidationSeverity.Error)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
