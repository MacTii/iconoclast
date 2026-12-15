using Iconoclast.Domain.Messaging;

namespace Iconoclast.Application.Messaging;

// A person as the Contacts app shows them: one name, every number saved for them.
public sealed record ContactEntry(string Name, IReadOnlyList<string> Numbers);

// Texts with one other side, oldest first. ContactName is filled when the address is a saved number.
public sealed record Conversation(string Address, string? ContactName, IReadOnlyList<SmsMessage> Messages)
{
    public SmsMessage Latest => Messages[^1];
}

// Shapes raw phone rows into what people expect to browse: contacts and conversations.
public static class AddressBook
{
    public static IReadOnlyList<ContactEntry> Contacts(IEnumerable<PhoneContact> rows) =>
        rows.GroupBy(r => r.ContactId ?? r.Name, StringComparer.Ordinal)
            .Select(g => new ContactEntry(
                g.First().Name,
                // The same number is often saved twice, once with the country code and once without.
                g.DistinctBy(r => PhoneNumbers.Key(r.Number)).Select(r => r.Number).ToList()))
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    public static IReadOnlyList<Conversation> Conversations(IEnumerable<SmsMessage> texts, IEnumerable<PhoneContact> contacts)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var contact in contacts)
            names.TryAdd(PhoneNumbers.Key(contact.Number), contact.Name);

        return texts
            .GroupBy(t => ThreadKey(t.Address), StringComparer.Ordinal)
            .Select(g =>
            {
                var messages = g.OrderBy(t => t.Date).ToList();
                return new Conversation(messages[^1].Address, names.GetValueOrDefault(g.Key), messages);
            })
            .OrderByDescending(c => c.Latest.Date)
            .ToList();
    }

    // Numbers are matched however they were written; sender names ("MyBank") and short codes as they are.
    private static string ThreadKey(string address) =>
        address.Count(char.IsAsciiDigit) >= 9 ? PhoneNumbers.Key(address) : address.Trim().ToUpperInvariant();
}
