namespace Iconoclast.Domain.Messaging;

// One phone number saved in the address book; a contact with two numbers is two of these.
public sealed record PhoneContact(string Name, string Number);
