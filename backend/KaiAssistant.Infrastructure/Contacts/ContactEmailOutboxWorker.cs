using KaiAssistant.Application.Contacts.Repositories;
using KaiAssistant.Application.Services;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace KaiAssistant.Infrastructure.Contacts;

public sealed class ContactEmailOutboxWorker(
    IContactEmailOutboxRepository outboxRepository,
    IContactSubmissionRepository submissionRepository,
    IEmailService emailService,
    ILogger<ContactEmailOutboxWorker> logger) : BackgroundService
{
    private readonly IContactEmailOutboxRepository _outbox = outboxRepository;
    private readonly IContactSubmissionRepository _submissions = submissionRepository;
    private readonly IEmailService _emailService = emailService;
    private readonly ILogger<ContactEmailOutboxWorker> _logger = logger;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await _outbox.RecoverExpiredLeasesAsync(stoppingToken).ConfigureAwait(false);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessOneAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Contact email outbox processing failed.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    private async Task ProcessOneAsync(CancellationToken cancellationToken)
    {
        var job = await _outbox.ClaimNextAsync(cancellationToken).ConfigureAwait(false);
        if (job is null) return;

        try
        {
            var status = job.EmailType switch
            {
                "owner" => await _emailService.SendContactEmailAsync(job.Name, job.Email, job.Message, cancellationToken).ConfigureAwait(false),
                "confirmation" => await _emailService.SendConfirmationEmailAsync(job.Name, job.Email, cancellationToken).ConfigureAwait(false),
                _ => throw new InvalidOperationException($"Unknown email type: {job.EmailType}")
            };

            if (status == EmailDeliveryStatus.Failed)
                throw new InvalidOperationException("Email provider did not accept the contact email.");

            await _outbox.MarkSentAsync(job.Id!, cancellationToken).ConfigureAwait(false);

            await UpdateSubmissionEmailStatusAsync(job.ContactSubmissionId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var nextAttempt = ComputeBackoff(job.Attempts);
            await _outbox.MarkFailedAsync(
                job.Id!,
                job.Attempts,
                nextAttempt,
                ex.Message,
                cancellationToken).ConfigureAwait(false);
            _logger.LogWarning("Contact email delivery attempt {Attempt} failed for submission {SubmissionId}. Error: {Error}", job.Attempts, job.ContactSubmissionId, ex.Message);
        }
    }

    private async Task UpdateSubmissionEmailStatusAsync(string submissionId, CancellationToken cancellationToken)
    {
        var pendingCount = await _outbox.CountPendingAsync(submissionId, cancellationToken).ConfigureAwait(false);
        var status = pendingCount == 0 ? "Delivered" : "Pending";
        await _submissions.UpdateEmailStatusAsync(submissionId, status, cancellationToken).ConfigureAwait(false);
    }

    private static DateTimeOffset ComputeBackoff(int attempts)
    {
        var baseMinutes = Math.Min(60, Math.Pow(2, Math.Min(attempts, 6)));
        var jitterSeconds = Random.Shared.Next(0, 30);
        return DateTimeOffset.UtcNow.AddMinutes(baseMinutes).AddSeconds(jitterSeconds);
    }
}
