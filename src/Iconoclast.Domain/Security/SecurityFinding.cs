namespace Iconoclast.Domain.Security;

public enum FindingSeverity
{
    High,
    Medium,
    Low,
    Info
}

// One thing worth the owner's attention. PackageName is set when an app is the cause.
public sealed record SecurityFinding(FindingSeverity Severity, string Title, string Explanation, string? PackageName = null);
