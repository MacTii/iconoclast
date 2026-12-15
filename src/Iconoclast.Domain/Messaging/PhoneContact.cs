namespace Iconoclast.Domain.Messaging;

// One phone number saved in the address book; a contact with two numbers is two of these.
// ContactId is Android's merged contact, the one entry the Contacts app shows for it.
public sealed record PhoneContact(string Name, string Number, string? ContactId = null);
