namespace Iconoclast.Domain.Messaging;

// Null counts mean the phone would not let ADB read that store; SMS is often protected.
public sealed record MessagesReport(int? TextCount, int? ContactCount, IReadOnlyList<MessageFinding> Findings);
