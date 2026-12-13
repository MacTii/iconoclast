namespace Iconoclast.Domain.Applications;

// Skala ryzyka wzorowana na Universal Android Debloater (UAD-ng), żeby móc
// bezpośrednio zasilać katalog ich bazą pakietów.
public enum RiskLevel
{
    Recommended,
    Advanced,
    Expert,
    Unsafe,
    Unknown
}
