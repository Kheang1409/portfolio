using KaiAssistant.Application.Contacts.Repositories;
using KaiAssistant.Domain.Entities.Contacts;
using Microsoft.Extensions.Logging;
using MongoDB.Driver;
using System;

namespace KaiAssistant.Infrastructure.Contacts.Repositories;

public sealed class ContactSubmissionRepository : IContactSubmissionRepository
{
    private readonly IMongoCollection<ContactSubmission> _submissions;
    private readonly ILogger<ContactSubmissionRepository> _logger;

    public ContactSubmissionRepository(
        IMongoDatabase database,
        ILogger<ContactSubmissionRepository> logger)
    {
        _submissions = database.GetCollection<ContactSubmission>("contact_submissions");
        _logger = logger;
    }

    public async Task AddAsync(
        ContactSubmission submission,
        CancellationToken cancellationToken = default)
    {
        await _submissions.InsertOneAsync(submission, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task CreateWithOutboxAsync(
        ContactSubmission submission,
        IEnumerable<ContactEmailOutbox> outboxEntries,
        CancellationToken cancellationToken = default)
    {
        var client = _submissions.Database.Client;
        var maxTransactionAttempts = 3;

        for (var txnAttempt = 0; txnAttempt < maxTransactionAttempts; txnAttempt++)
        {
            using var session = await client.StartSessionAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            session.StartTransaction();

            try
            {
                await _submissions.InsertOneAsync(session, submission, cancellationToken: cancellationToken).ConfigureAwait(false);

                var submissionId = submission.Id ?? string.Empty;
                var outboxDb = _submissions.Database.GetCollection<ContactEmailOutbox>("contact_email_outbox");
                foreach (var entry in outboxEntries)
                {
                    entry.ContactSubmissionId = submissionId;
                    await outboxDb.InsertOneAsync(session, entry, cancellationToken: cancellationToken).ConfigureAwait(false);
                }

                await CommitWithRetryAsync(session, cancellationToken).ConfigureAwait(false);
                return; // committed successfully
            }
            catch (MongoWriteException ex) when (IsDuplicateKeyError(ex))
            {
                try { await session.AbortTransactionAsync(cancellationToken).ConfigureAwait(false); } catch { /* transaction already ended */ }
                _logger.LogWarning("Duplicate key detected while creating contact submission {IdempotencyKey}.", submission.IdempotencyKey);
                throw;
            }
            catch (MongoCommandException ex) when (IsTransientTransactionError(ex))
            {
                try { await session.AbortTransactionAsync(cancellationToken).ConfigureAwait(false); } catch { /* transaction already ended */ }
                if (txnAttempt == maxTransactionAttempts - 1)
                {
                    _logger.LogError(ex, "Transaction failed after {MaxAttempts} attempts for submission {IdempotencyKey}.", maxTransactionAttempts, submission.IdempotencyKey);
                    throw;
                }
                _logger.LogWarning(ex, "Transaction attempt {Attempt} of {MaxAttempts} failed for submission {IdempotencyKey}; retrying whole transaction.", txnAttempt + 1, maxTransactionAttempts, submission.IdempotencyKey);
                await Task.Delay(TimeSpan.FromMilliseconds(100 * (txnAttempt + 1)), cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                try { await session.AbortTransactionAsync(cancellationToken).ConfigureAwait(false); } catch { /* transaction already ended */ }
                throw;
            }
        }
    }

    /// <summary>
    /// Retries CommitTransactionAsync on the same session when the result is unknown
    /// (UnknownTransactionCommitResult). Per MongoDB driver guidance, an uncertain commit
    /// may have succeeded, so the commit operation itself is retried rather than rerunning
    /// the whole transaction. Unique indexes on IdempotencyKey/MessageId make a blind
    /// re-insert safe if the caller retries with the same idempotency key.
    /// </summary>
    private static async Task CommitWithRetryAsync(IClientSessionHandle session, CancellationToken cancellationToken)
    {
        const int maxCommitRetries = 3;
        for (var commitAttempt = 0; commitAttempt < maxCommitRetries; commitAttempt++)
        {
            try
            {
                await session.CommitTransactionAsync(cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (MongoCommandException ex) when (IsUnknownCommitResult(ex))
            {
                if (commitAttempt == maxCommitRetries - 1)
                {
                    throw;
                }
                await Task.Delay(TimeSpan.FromMilliseconds(50 * (commitAttempt + 1)), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    internal static bool IsDuplicateKeyError(MongoWriteException ex)
    {
        var message = ex.Message ?? string.Empty;
        return message.Contains("duplicate key", StringComparison.OrdinalIgnoreCase)
            || message.Contains("E11000", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsTransientTransactionError(MongoCommandException ex)
    {
        var message = ex.Message ?? string.Empty;
        return ex.Code == 112   // WriteConflict
            || message.Contains("WriteConflict", StringComparison.OrdinalIgnoreCase)
            || message.Contains("conflicted with another operation", StringComparison.OrdinalIgnoreCase)
            || message.Contains("TransientTransactionError", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsUnknownCommitResult(MongoCommandException ex)
    {
        var message = ex.Message ?? string.Empty;
        return message.Contains("UnknownTransactionCommitResult", StringComparison.OrdinalIgnoreCase)
            || message.Contains("commitTransaction failed", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<ContactSubmission?> GetByIdempotencyKeyAsync(
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        return await _submissions
            .Find(x => x.IdempotencyKey == idempotencyKey)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<ContactSubmission?> FindDuplicateAsync(
        string email,
        string messageHash,
        DateTimeOffset createdAfter,
        CancellationToken cancellationToken = default)
    {
        return await _submissions
            .Find(x => x.Email == email
                && x.MessageHash == messageHash
                && x.CreatedAtUtc >= createdAfter)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task UpdateEmailStatusAsync(
        string submissionId,
        string emailStatus,
        CancellationToken cancellationToken = default)
    {
        await _submissions.UpdateOneAsync(
            x => x.Id == submissionId,
            Builders<ContactSubmission>.Update.Set(x => x.EmailStatus, emailStatus),
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ContactSubmission>> FindOrphanedPendingAsync(
        CancellationToken cancellationToken = default)
    {
        // Find submissions with EmailStatus=Pending that have no outbox entries.
        // We can't do a $lookup directly with the LINQ provider in a simple way,
        // so we fetch pending submissions and check each one against the outbox.
        var pending = await _submissions
            .Find(x => x.EmailStatus == "Pending")
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (pending.Count == 0)
            return Array.Empty<ContactSubmission>();

        var outboxDb = _submissions.Database.GetCollection<ContactEmailOutbox>("contact_email_outbox");
        var orphaned = new List<ContactSubmission>();

        foreach (var sub in pending)
        {
            var hasOutbox = await outboxDb
                .Find(x => x.ContactSubmissionId == sub.Id)
                .AnyAsync(cancellationToken)
                .ConfigureAwait(false);
            if (!hasOutbox)
            {
                orphaned.Add(sub);
            }
        }

        return orphaned;
    }
}
