using KaiAssistant.Domain.Entities.Contacts;
using System.Threading;
using System.Threading.Tasks;

namespace KaiAssistant.Application.Contacts.Repositories;

/// <summary>
/// Persistence abstraction for contact submissions. Keeps MongoDB-specific
/// concerns out of the Application layer.
/// </summary>
public interface IContactSubmissionRepository
{
    /// <summary>Adds a new submission. Throws on duplicate idempotency key.</summary>
    Task AddAsync(ContactSubmission submission, CancellationToken cancellationToken = default);

    /// <summary>Atomically creates a submission and its outbox entries in a single transaction.</summary>
    Task CreateWithOutboxAsync(
        ContactSubmission submission,
        IEnumerable<ContactEmailOutbox> outboxEntries,
        CancellationToken cancellationToken = default);

    /// <summary>Checks whether an idempotency key has already been processed.</summary>
    Task<ContactSubmission?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken = default);

    /// <summary>Finds a near-duplicate submission (same email + message hash within a time window).</summary>
    Task<ContactSubmission?> FindDuplicateAsync(
        string email,
        string messageHash,
        DateTimeOffset createdAfter,
        CancellationToken cancellationToken = default);

    /// <summary>Updates the email delivery status of a submission.</summary>
    Task UpdateEmailStatusAsync(string submissionId, string emailStatus, CancellationToken cancellationToken = default);

    /// <summary>Finds submissions whose email is still pending but have no outbox entries (orphaned).</summary>
    Task<IReadOnlyList<ContactSubmission>> FindOrphanedPendingAsync(CancellationToken cancellationToken = default);
}
