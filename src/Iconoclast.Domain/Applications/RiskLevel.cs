namespace Iconoclast.Domain.Applications;

// Risk scale modeled on Universal Android Debloater (UAD-ng), so the catalog
// can be fed directly from their package database.
public enum RiskLevel
{
    Recommended,
    Advanced,
    Expert,
    Unsafe,
    Unknown
}
