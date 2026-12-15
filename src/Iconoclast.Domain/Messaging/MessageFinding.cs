using Iconoclast.Domain.Security;

namespace Iconoclast.Domain.Messaging;

// A text or an address-book entry that deserves a second look. Subject is who it is about
// (a sender or a contact), Detail what the user should read (the message, the numbers).
public sealed record MessageFinding(
    FindingSeverity Severity,
    string Subject,
    string Detail,
    IReadOnlyList<string> Reasons,
    DateTimeOffset? Date = null);
