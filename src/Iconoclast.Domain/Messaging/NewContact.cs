namespace Iconoclast.Domain.Messaging;

// A contact to add to a phone: one person, one or more numbers.
public sealed record NewContact(string Name, IReadOnlyList<string> Numbers);
