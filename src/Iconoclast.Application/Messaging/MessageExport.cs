using System.Globalization;
using System.Text;
using Iconoclast.Domain.Messaging;

namespace Iconoclast.Application.Messaging;

// File formats for taking contacts and texts off the phone, e.g. before a factory reset.
public static class MessageExport
{
    // vCard 3.0 is what both Android's and Google Contacts' importers accept. A person with several
    // numbers becomes one card, the way they were saved.
    public static string ToVCard(IEnumerable<PhoneContact> contacts)
    {
        var sb = new StringBuilder();
        foreach (var person in contacts.GroupBy(c => c.ContactId ?? c.Name, StringComparer.Ordinal))
        {
            var name = person.First().Name;
            sb.Append("BEGIN:VCARD\r\nVERSION:3.0\r\n");
            sb.Append("FN:").Append(EscapeVCard(name)).Append("\r\n");
            sb.Append("N:").Append(EscapeVCard(name)).Append(";;;;\r\n");
            // A number saved twice in different formats would otherwise come back twice after import.
            foreach (var number in person.DistinctBy(c => PhoneNumbers.Key(c.Number)).Select(c => c.Number))
                sb.Append("TEL;TYPE=CELL:").Append(EscapeVCard(number)).Append("\r\n");
            sb.Append("END:VCARD\r\n");
        }
        return sb.ToString();
    }

    public static string ToCsv(IEnumerable<SmsMessage> texts)
    {
        var sb = new StringBuilder("Date,Direction,Number,Message\r\n");
        foreach (var text in texts.OrderBy(t => t.Date))
        {
            sb.Append(CsvField(text.Date.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))).Append(',')
              .Append(text.Incoming ? "Received" : "Sent").Append(',')
              .Append(CsvField(text.Address)).Append(',')
              .Append(CsvField(text.Body)).Append("\r\n");
        }
        return sb.ToString();
    }

    private static string EscapeVCard(string value) =>
        value.Replace("\\", "\\\\").Replace(",", "\\,").Replace(";", "\\;").Replace("\r\n", "\\n").Replace("\n", "\\n");

    private static string CsvField(string value)
    {
        // Texts come from strangers: a body starting with "=" would run as a formula once the file is
        // opened in a spreadsheet, so such fields are defused with a leading apostrophe.
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' && !IsPhoneNumber(value))
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static bool IsPhoneNumber(string value) =>
        value[0] == '+' && value.Skip(1).All(c => char.IsAsciiDigit(c) || c == ' ');
}
