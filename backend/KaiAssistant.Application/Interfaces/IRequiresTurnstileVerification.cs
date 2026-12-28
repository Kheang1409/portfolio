namespace KaiAssistant.Application.Interfaces;

/// <summary>
/// Marker interface for requests that require Cloudflare Turnstile verification
/// before the handler is executed.
/// </summary>
public interface IRequiresTurnstileVerification;

/// <summary>
/// Request contract that carries a Cloudflare Turnstile token for verification.
/// </summary>
public interface ITurnstileVerifiableRequest : IRequiresTurnstileVerification
{
    string? TurnstileToken { get; }
}
