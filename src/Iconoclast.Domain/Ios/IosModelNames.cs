namespace Iconoclast.Domain.Ios;

// Apple reports hardware identifiers ("iPhone17,3"); the number is not the marketing name, so
// it has to be looked up. A model newer than this table falls back to the identifier itself.
public static class IosModelNames
{
    private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
    {
        ["iPhone11,2"] = "iPhone XS",
        ["iPhone11,4"] = "iPhone XS Max",
        ["iPhone11,6"] = "iPhone XS Max",
        ["iPhone11,8"] = "iPhone XR",
        ["iPhone12,1"] = "iPhone 11",
        ["iPhone12,3"] = "iPhone 11 Pro",
        ["iPhone12,5"] = "iPhone 11 Pro Max",
        ["iPhone12,8"] = "iPhone SE (2nd generation)",
        ["iPhone13,1"] = "iPhone 12 mini",
        ["iPhone13,2"] = "iPhone 12",
        ["iPhone13,3"] = "iPhone 12 Pro",
        ["iPhone13,4"] = "iPhone 12 Pro Max",
        ["iPhone14,2"] = "iPhone 13 Pro",
        ["iPhone14,3"] = "iPhone 13 Pro Max",
        ["iPhone14,4"] = "iPhone 13 mini",
        ["iPhone14,5"] = "iPhone 13",
        ["iPhone14,6"] = "iPhone SE (3rd generation)",
        ["iPhone14,7"] = "iPhone 14",
        ["iPhone14,8"] = "iPhone 14 Plus",
        ["iPhone15,2"] = "iPhone 14 Pro",
        ["iPhone15,3"] = "iPhone 14 Pro Max",
        ["iPhone15,4"] = "iPhone 15",
        ["iPhone15,5"] = "iPhone 15 Plus",
        ["iPhone16,1"] = "iPhone 15 Pro",
        ["iPhone16,2"] = "iPhone 15 Pro Max",
        ["iPhone17,1"] = "iPhone 16 Pro",
        ["iPhone17,2"] = "iPhone 16 Pro Max",
        ["iPhone17,3"] = "iPhone 16",
        ["iPhone17,4"] = "iPhone 16 Plus",
        ["iPhone17,5"] = "iPhone 16e",
        ["iPhone18,1"] = "iPhone 17 Pro",
        ["iPhone18,2"] = "iPhone 17 Pro Max",
        ["iPhone18,3"] = "iPhone 17",
        ["iPhone18,4"] = "iPhone Air",
    };

    public static string Of(string? productType) =>
        productType is null ? "iPhone" : Names.GetValueOrDefault(productType, productType);

    // Apple rates the batteries of the iPhone 15 and later for 80 % of their capacity after
    // 1000 full cycles; earlier models after 500.
    public static int RatedCycles(string? productType)
    {
        if (productType is null || !productType.StartsWith("iPhone", StringComparison.Ordinal))
            return 500;
        var digits = productType["iPhone".Length..].Split(',')[0];
        // "iPhone15,x" covers both the 14 Pro (,2 ,3) and the 15 (,4 ,5).
        var isIphone15OrLater = (int.TryParse(digits, out var generation) && generation > 15)
                                || productType is "iPhone15,4" or "iPhone15,5";
        return isIphone15OrLater ? 1000 : 500;
    }
}
