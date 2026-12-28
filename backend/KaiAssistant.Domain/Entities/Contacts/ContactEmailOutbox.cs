using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace KaiAssistant.Domain.Entities.Contacts;

public sealed class ContactEmailOutbox
{
    [BsonId, BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    public string ContactSubmissionId { get; set; } = string.Empty;

    /// <summary>Stable, unique message ID for idempotent delivery deduplication.</summary>
    public string MessageId { get; set; } = string.Empty;

    /// <summary>"owner" or "confirmation" — which email to send.</summary>
    public string EmailType { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;

    /// <summary>Pending, Sent, Failed, or DeadLetter.</summary>
    public string Status { get; set; } = "Pending";

    public int Attempts { get; set; }
    public DateTimeOffset NextAttemptAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? SentAtUtc { get; set; }
    public DateTimeOffset? LastAttemptAtUtc { get; set; }
    public DateTimeOffset? LockExpiresAtUtc { get; set; }
    public DateTimeOffset RetainUntilUtc { get; set; } = DateTimeOffset.UtcNow.AddDays(30);
    public string? LastError { get; set; }
}
