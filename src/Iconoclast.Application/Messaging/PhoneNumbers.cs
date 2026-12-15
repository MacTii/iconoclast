namespace Iconoclast.Application.Messaging;

internal static class PhoneNumbers
{
    // The last nine digits identify a number with or without its country code and formatting
    // ("+48 600 100 200", "600-100-200"), which is all matching within one address book needs.
    public static string Key(string number)
    {
        var digits = new string(number.Where(char.IsAsciiDigit).ToArray());
        return digits.Length >= 9 ? digits[^9..] : digits;
    }
}
