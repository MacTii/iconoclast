namespace Iconoclast.Domain.Messaging;

// One text message as stored on the phone. Address is the other side: sender for incoming
// messages, recipient for sent ones; it can be a name (e.g. a bank's sender ID) rather than a number.
public sealed record SmsMessage(string Address, DateTimeOffset Date, bool Incoming, string Body);
