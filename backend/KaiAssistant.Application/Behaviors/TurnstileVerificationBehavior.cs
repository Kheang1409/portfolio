using FluentValidation;
using KaiAssistant.Application.Interfaces;
using KaiAssistant.Application.Options;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KaiAssistant.Application.Behaviors;

public sealed class TurnstileVerificationBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    private readonly ITurnstileVerificationService _verificationService;
    private readonly IClientContextAccessor _clientContextAccessor;
    private readonly TurnstileOptions _options;
    private readonly ILogger<TurnstileVerificationBehavior<TRequest, TResponse>> _logger;

    public TurnstileVerificationBehavior(
        ITurnstileVerificationService verificationService,
        IClientContextAccessor clientContextAccessor,
        IOptions<TurnstileOptions> options,
        ILogger<TurnstileVerificationBehavior<TRequest, TResponse>> logger)
    {
        _verificationService = verificationService;
        _clientContextAccessor = clientContextAccessor;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        if (request is not IRequiresTurnstileVerification)
        {
            return await next().ConfigureAwait(false);
        }

        if (string.IsNullOrWhiteSpace(_options.SecretKey))
        {
            if (_options.EnforceVerification)
            {
                _logger.LogWarning("Turnstile enforcement is enabled but the secret key is not configured; rejecting {RequestType}.", typeof(TRequest).Name);
                throw new ValidationException(new[]
                {
                    new FluentValidation.Results.ValidationFailure(
                        "turnstileToken",
                        "Turnstile verification is required but not configured.")
                    {
                        ErrorCode = "turnstile_not_configured"
                    }
                });
            }
            _logger.LogDebug("Turnstile secret key is not configured; skipping verification for {RequestType}.", typeof(TRequest).Name);
            return await next().ConfigureAwait(false);
        }

        var token = (request as ITurnstileVerifiableRequest)?.TurnstileToken ?? string.Empty;
        var remoteIp = _clientContextAccessor.GetClientIp();

        var result = await _verificationService.VerifyAsync(token, remoteIp, cancellationToken).ConfigureAwait(false);

        if (!result.IsValid)
        {
            _logger.LogWarning(
                "Turnstile verification failed for {RequestType}. ErrorCode={ErrorCode}, ErrorMessage={ErrorMessage}",
                typeof(TRequest).Name, result.ErrorCode, result.ErrorMessage);

            throw new ValidationException(new[]
            {
                new FluentValidation.Results.ValidationFailure(
                    "turnstileToken",
                    result.ErrorMessage ?? "Turnstile verification failed.")
                {
                    ErrorCode = result.ErrorCode ?? "turnstile_verification_failed"
                }
            });
        }

        return await next().ConfigureAwait(false);
    }
}
