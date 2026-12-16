using System.Text;
using Iconoclast.Domain.Messaging;

namespace Iconoclast.Application.Messaging;

// Moving contacts between phones: what the target is missing, and reading vCard files.
public static class ContactImport
{
    // A person is skipped when any of their numbers is already saved on the target, under whatever
    // name: adding them would only make a second entry for someone the phone already knows.
    public static IReadOnlyList<NewContact> MissingOn(IEnumerable<PhoneContact> source, IEnumerable<PhoneContact> target)
    {
        var known = target.Select(c => PhoneNumbers.Key(c.Number)).ToHashSet(StringComparer.Ordinal);
        return AddressBook.Contacts(source)
            .Where(c => c.Numbers.Count > 0 && !c.Numbers.Any(n => known.Contains(PhoneNumbers.Key(n))))
            .Select(c => new NewContact(c.Name, c.Numbers))
            .ToList();
    }

    // The name a number is saved under, matched however it was written (+44 7700…, 07700-…).
    public static string? OwnerOf(IEnumerable<PhoneContact> contacts, string number)
    {
        var key = PhoneNumbers.Key(number);
        return contacts.FirstOrDefault(c => PhoneNumbers.Key(c.Number) == key)?.Name;
    }

    // Reads the parts of vCard 2.1, 3.0 and 4.0 a phone book needs: the name and the numbers.
    // Phones still write 2.1 with quoted-printable names ("FN;CHARSET=UTF-8;ENCODING=QUOTED-PRINTABLE:"),
    // which is how non-ASCII letters such as Polish ones survive, so that is decoded too.
    public static IReadOnlyList<PhoneContact> ReadVCard(string text)
    {
        var contacts = new List<PhoneContact>();
        string? formatted = null, structured = null;
        var numbers = new List<string>();
        var card = 0;

        foreach (var line in UnfoldLines(text))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0)
                continue;
            var head = line[..colon];
            var value = line[(colon + 1)..];
            var parts = head.Split(';');
            var property = parts[0].Split('.')[^1].ToUpperInvariant();
            if (parts.Skip(1).Any(p => p.Equals("ENCODING=QUOTED-PRINTABLE", StringComparison.OrdinalIgnoreCase)))
                value = DecodeQuotedPrintable(value);

            switch (property)
            {
                case "BEGIN" when value.Trim().Equals("VCARD", StringComparison.OrdinalIgnoreCase):
                    formatted = structured = null;
                    numbers.Clear();
                    card++;
                    break;
                case "FN":
                    formatted = Unescape(value).Trim();
                    break;
                case "N":
                    // Family;Given;Middle;Prefix;Suffix, shown the usual way round.
                    var n = value.Split(';').Select(p => Unescape(p).Trim()).ToArray();
                    structured = string.Join(' ', new[] { n.ElementAtOrDefault(3), n.ElementAtOrDefault(1),
                        n.ElementAtOrDefault(2), n.ElementAtOrDefault(0), n.ElementAtOrDefault(4) }.Where(p => !string.IsNullOrEmpty(p)));
                    break;
                case "TEL":
                    var number = Unescape(value).Trim();
                    if (number.StartsWith("tel:", StringComparison.OrdinalIgnoreCase))
                        number = number[4..];
                    if (number.Any(char.IsAsciiDigit))
                        numbers.Add(number);
                    break;
                case "END" when value.Trim().Equals("VCARD", StringComparison.OrdinalIgnoreCase):
                    var name = !string.IsNullOrWhiteSpace(formatted) ? formatted
                        : !string.IsNullOrWhiteSpace(structured) ? structured
                        : numbers.FirstOrDefault() ?? "";
                    // The card number keeps two people with the same name apart, as the phone does.
                    contacts.AddRange(numbers.Select(num => new PhoneContact(name, num, $"vcard-{card}")));
                    break;
            }
        }
        return contacts;
    }

    // A line starting with a space or tab continues the previous one (RFC 6350 folding), and a
    // quoted-printable value ending in "=" continues on the next line.
    private static IEnumerable<string> UnfoldLines(string text)
    {
        var current = new StringBuilder();
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            if (raw.Length > 0 && (raw[0] == ' ' || raw[0] == '\t'))
            {
                current.Append(raw, 1, raw.Length - 1);
                continue;
            }
            if (current.Length > 0 && current[^1] == '=' && IsQuotedPrintable(current.ToString()))
            {
                current.Length--;
                current.Append(raw);
                continue;
            }
            if (current.Length > 0)
                yield return current.ToString();
            current.Clear().Append(raw);
        }
        if (current.Length > 0)
            yield return current.ToString();
    }

    private static bool IsQuotedPrintable(string line) =>
        line.IndexOf(':') is var colon and > 0 &&
        line[..colon].Contains("QUOTED-PRINTABLE", StringComparison.OrdinalIgnoreCase);

    private static string DecodeQuotedPrintable(string value)
    {
        var bytes = new List<byte>();
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '=' && i + 2 < value.Length && Uri.IsHexDigit(value[i + 1]) && Uri.IsHexDigit(value[i + 2]))
            {
                bytes.Add(Convert.ToByte(value.Substring(i + 1, 2), 16));
                i += 2;
            }
            else
            {
                bytes.AddRange(Encoding.UTF8.GetBytes(value[i].ToString()));
            }
        }
        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    private static string Unescape(string value) =>
        value.Replace("\\n", " ").Replace("\\N", " ").Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\");
}
