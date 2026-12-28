using KaiAssistant.Application.Contacts.Repositories;
using KaiAssistant.Domain.Entities.Contacts;
using Microsoft.Extensions.Logging;
using MongoDB.Driver;

namespace KaiAssistant.Infrastructure.Contacts.Repositories;

public sealed class ContactEmailOutboxRepository : IContactEmailOutboxRepository
{
    private readonly IMongoCollection<ContactEmailOutbox> _outbox;
    private readonly ILogger<ContactEmailOutboxRepository> _logger;

    private const int MaxAttempts = 10;

    public ContactEmailOutboxRepository(
        IMongoDatabase database,
        ILogger<ContactEmailOutboxRepository> logger)
    {
        _outbox = database.GetCollection<ContactEmailOutbox>("contact_email_outbox");
        _logger = logger;
    }

    public async Task AddAsync(
        ContactEmailOutbox entry,
        CancellationToken cancellationToken = default)
    {
        await _outbox.InsertOneAsync(entry, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task<ContactEmailOutbox?> ClaimNextAsync(
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var leaseUntil = now.AddMinutes(10);

        return await _outbox.FindOneAndUpdateAsync(
            x => x.Status == "Pending"
                && x.NextAttemptAtUtc <= now
                && (x.LockExpiresAtUtc == null || x.LockExpiresAtUtc <= now),
            Builders<ContactEmailOutbox>.Update
                .Inc(x => x.Attempts, 1)
                .Set(x => x.LastAttemptAtUtc, now)
                .Set(x => x.LockExpiresAtUtc, leaseUntil),
            new FindOneAndUpdateOptions<ContactEmailOutbox>
            {
                ReturnDocument = ReturnDocument.After,
                Sort = Builders<ContactEmailOutbox>.Sort.Ascending(x => x.NextAttemptAtUtc)
            },
            cancellationToken).ConfigureAwait(false);
    }

    public async Task MarkSentAsync(
        string id,
        CancellationToken cancellationToken = default)
    {
        await _outbox.UpdateOneAsync(
            x => x.Id == id && x.Status != "Sent",
            Builders<ContactEmailOutbox>.Update
                .Set(x => x.Status, "Sent")
                .Set(x => x.SentAtUtc, DateTimeOffset.UtcNow)
                .Set(x => x.LockExpiresAtUtc, (DateTimeOffset?)null)
                .Unset(x => x.LastError),
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task MarkFailedAsync(
        string id,
        int attempts,
        DateTimeOffset nextAttemptAtUtc,
        string? lastError,
        CancellationToken cancellationToken = default)
    {
        var update = Builders<ContactEmailOutbox>.Update
            .Set(x => x.NextAttemptAtUtc, nextAttemptAtUtc)
            .Set(x => x.LockExpiresAtUtc, (DateTimeOffset?)null)
            .Set(x => x.LastError, lastError);

        if (attempts >= MaxAttempts)
        {
            update = update
                .Set(x => x.Status, "DeadLetter")
                .Set(x => x.LockExpiresAtUtc, (DateTimeOffset?)null);
        }

        await _outbox.UpdateOneAsync(
            x => x.Id == id && x.Status != "Sent" && x.Status != "DeadLetter",
            update,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task MarkDeadLetterAsync(
        string id,
        string? lastError,
        CancellationToken cancellationToken = default)
    {
        await _outbox.UpdateOneAsync(
            x => x.Id == id,
            Builders<ContactEmailOutbox>.Update
                .Set(x => x.Status, "DeadLetter")
                .Set(x => x.LastError, lastError)
                .Set(x => x.LockExpiresAtUtc, (DateTimeOffset?)null)
                .Set(x => x.NextAttemptAtUtc, DateTimeOffset.UtcNow.AddYears(1)),
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task<ContactEmailOutbox?> GetByIdAsync(
        string id,
        CancellationToken cancellationToken = default)
    {
        return await _outbox.Find(x => x.Id == id).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> CountPendingAsync(
        string contactSubmissionId,
        CancellationToken cancellationToken = default)
    {
        return (int)await _outbox.CountDocumentsAsync(
            x => x.ContactSubmissionId == contactSubmissionId && x.Status != "Sent",
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task RecoverExpiredLeasesAsync(
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var result = await _outbox.UpdateManyAsync(
            x => x.Status == "Pending"
                && x.LockExpiresAtUtc != null
                && x.LockExpiresAtUtc <= now,
            Builders<ContactEmailOutbox>.Update
                .Set(x => x.LockExpiresAtUtc, (DateTimeOffset?)null)
                .Set(x => x.NextAttemptAtUtc, DateTimeOffset.UtcNow),
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (result.ModifiedCount > 0)
        {
            _logger.LogInformation("Recovered {Count} expired outbox leases.", result.ModifiedCount);
        }
    }

    public async Task<IReadOnlyList<ContactEmailOutbox>> GetDeadLettersAsync(
        CancellationToken cancellationToken = default)
    {
        return await _outbox
            .Find(x => x.Status == "DeadLetter")
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}
