using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace KaiAssistant.Domain.Entities.Contacts;

public sealed class ContactSubmission
{
    [BsonId, BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    /// <summary>Client-supplied idempotency key, or server-generated GUID when absent.</summary>
    public string IdempotencyKey { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;

    /// <summary>SHA-256 of the normalized message, used for duplicate detection.</summary>
    public string MessageHash { get; set; } = string.Empty;

    public string? TurnstileToken { get; set; }
    public string? Honeypot { get; set; }

    /// <summary>IP address of the submitting client (after trusted forwarded-header processing).</summary>
    public string? ClientIp { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>Submission overall status.</summary>
    public string Status { get; set; } = "Received";

    /// <summary>Last known email delivery outcome for this submission.</summary>
    public string EmailStatus { get; set; } = "Pending";
}
