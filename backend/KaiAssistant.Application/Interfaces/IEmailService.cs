namespace KaiAssistant.Application.Services;

/// <summary>
/// Explicit email delivery outcome. Replaces the ambiguous Task<bool> which conflated
/// "successfully sent" with "skipped because email is disabled" and "delivery failed."
/// </summary>
public enum EmailDeliveryStatus
{
    /// <summary>Email was sent successfully.</summary>
    Sent,
    /// <summary>Email delivery is disabled; the message was not attempted.</summary>
    Skipped,
    /// <summary>Email delivery was attempted but failed (SMTP error, timeout, etc.).</summary>
    Failed,
}

public interface IEmailService
{
    Task<EmailDeliveryStatus> SendContactEmailAsync(string Name, string Email, string Message, CancellationToken cancellationToken = default);
    Task<EmailDeliveryStatus> SendConfirmationEmailAsync(string Name, string Email, CancellationToken cancellationToken = default);
    Task<EmailDeliveryStatus> SendDonationReceiptAsync(string name, string email, decimal amount, string currency, CancellationToken cancellationToken = default);
}
