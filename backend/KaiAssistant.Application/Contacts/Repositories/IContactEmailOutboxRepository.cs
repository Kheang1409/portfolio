using KaiAssistant.Domain.Entities.Contacts;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace KaiAssistant.Application.Contacts.Repositories;

/// <summary>
/// Persistence abstraction for contact email outbox entries. Keeps MongoDB-specific
/// concerns (leases, locking, retry scheduling) out of the Application layer.
/// </summary>
public interface IContactEmailOutboxRepository
{
    /// <summary>Adds a new outbox entry.</summary>
    Task AddAsync(ContactEmailOutbox entry, CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically claims the next pending outbox job by acquiring a lease.
    /// Returns null when no job is due for processing.
    /// </summary>
    Task<ContactEmailOutbox?> ClaimNextAsync(CancellationToken cancellationToken = default);

    /// <summary>Marks an outbox entry as successfully sent.</summary>
    Task MarkSentAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks an outbox entry as failed and schedules a retry.
    /// When attempts exceed the configured maximum, the entry is moved to a dead-letter state.
    /// </summary>
    Task MarkFailedAsync(
        string id,
        int attempts,
        DateTimeOffset nextAttemptAtUtc,
        string? lastError,
        CancellationToken cancellationToken = default);

    /// <summary>Marks an outbox entry as a dead letter requiring manual intervention.</summary>
    Task MarkDeadLetterAsync(string id, string? lastError, CancellationToken cancellationToken = default);

    /// <summary>Gets an outbox entry by its ID.</summary>
    Task<ContactEmailOutbox?> GetByIdAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>Counts unsent outbox entries for a submission.</summary>
    Task<int> CountPendingAsync(string contactSubmissionId, CancellationToken cancellationToken = default);

    /// <summary>Recovers leases that have expired but whose entries are still unsent.</summary>
    Task RecoverExpiredLeasesAsync(CancellationToken cancellationToken = default);

    /// <summary>Returns dead-letter entries for troubleshooting.</summary>
    Task<IReadOnlyList<ContactEmailOutbox>> GetDeadLettersAsync(CancellationToken cancellationToken = default);
}
