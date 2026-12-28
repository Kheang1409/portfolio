using KaiAssistant.Application.Contacts.Commands;
using KaiAssistant.Application.Contacts.Repositories;
using KaiAssistant.Domain.Entities.Contacts;
using MediatR;
using Microsoft.Extensions.Logging;
using System.Security.Cryptography;
using System.Text;

namespace KaiAssistant.Application.Contacts.Handlers;

public sealed class ContactCommandHandler : IRequestHandler<ContactCommand>
{
    private readonly IContactSubmissionRepository _submissions;
    private readonly IContactEmailOutboxRepository _outbox;
    private readonly ILogger<ContactCommandHandler> _logger;

    public ContactCommandHandler(
        IContactSubmissionRepository submissions,
        IContactEmailOutboxRepository outbox,
        ILogger<ContactCommandHandler> logger)
    {
        _submissions = submissions;
        _outbox = outbox;
        _logger = logger;
    }

    public async Task Handle(ContactCommand command, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Processing contact message from {Email} with name {Name}.", command.Email, command.Name);

        var idempotencyKey = !string.IsNullOrWhiteSpace(command.IdempotencyKey)
            ? command.IdempotencyKey!
            : Guid.NewGuid().ToString("N");

        var existing = await _submissions.GetByIdempotencyKeyAsync(idempotencyKey, cancellationToken).ConfigureAwait(false);
        if (existing is not null)
        {
            _logger.LogInformation("Duplicate contact submission ignored for idempotency key {IdempotencyKey}.", idempotencyKey);
            return;
        }

        var messageHash = ComputeMessageHash(command.Message);
        var recentCutoff = DateTimeOffset.UtcNow.AddHours(-24);
        var duplicate = await _submissions.FindDuplicateAsync(command.Email, messageHash, recentCutoff, cancellationToken).ConfigureAwait(false);
        if (duplicate is not null)
        {
            _logger.LogInformation("Near-duplicate contact submission ignored for {Email}.", command.Email);
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var retainUntil = now.AddDays(30);
        var messageIdBase = Guid.NewGuid().ToString("N");

        var submission = new ContactSubmission
        {
            IdempotencyKey = idempotencyKey,
            Name = command.Name,
            Email = command.Email,
            Message = command.Message,
            MessageHash = messageHash,
            TurnstileToken = command.TurnstileToken,
            Honeypot = command.Honeypot,
            ClientIp = command.ClientIp,
            Status = "Received",
            EmailStatus = "Pending",
            CreatedAtUtc = now
        };

        var outboxEntries = new[]
        {
            new ContactEmailOutbox
            {
                ContactSubmissionId = submission.IdempotencyKey,
                EmailType = "owner",
                Name = command.Name,
                Email = command.Email,
                Message = command.Message,
                MessageId = $"{messageIdBase}-owner",
                Status = "Pending",
                NextAttemptAtUtc = now,
                RetainUntilUtc = retainUntil
            },
            new ContactEmailOutbox
            {
                ContactSubmissionId = submission.IdempotencyKey,
                EmailType = "confirmation",
                Name = command.Name,
                Email = command.Email,
                Message = command.Message,
                MessageId = $"{messageIdBase}-confirmation",
                Status = "Pending",
                NextAttemptAtUtc = now,
                RetainUntilUtc = retainUntil
            }
        };

        try
        {
            await _submissions.CreateWithOutboxAsync(submission, outboxEntries, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsDuplicateKeyError(ex))
        {
            _logger.LogInformation("Concurrent duplicate contact submission for idempotency key {IdempotencyKey}.", idempotencyKey);
            return;
        }

        _logger.LogInformation("Contact submission {IdempotencyKey} persisted atomically with outbox entries for {Email}.", idempotencyKey, command.Email);
    }

    private static bool IsDuplicateKeyError(Exception ex)
    {
        var message = ex.Message ?? string.Empty;
        return message.Contains("duplicate key", StringComparison.OrdinalIgnoreCase)
            || message.Contains("E11000", StringComparison.OrdinalIgnoreCase);
    }

    private static string ComputeMessageHash(string? message)
    {
        using var sha = SHA256.Create();
        var bytes = Encoding.UTF8.GetBytes(message?.Trim() ?? string.Empty);
        return Convert.ToHexString(sha.ComputeHash(bytes));
    }
}
