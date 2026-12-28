using System.Threading;
using System.Threading.Tasks;

namespace KaiAssistant.Application.Interfaces;

public interface ITurnstileVerificationService
{
    Task<TurnstileVerificationResult> VerifyAsync(
        string token,
        string? remoteIp,
        CancellationToken cancellationToken = default);
}

public record TurnstileVerificationResult(
    bool IsValid,
    string? ErrorCode = null,
    string? ErrorMessage = null);
