using System.Net.Http.Json;
using KaiAssistant.Application.Interfaces;
using KaiAssistant.Application.Options;
using Microsoft.Extensions.Options;

namespace KaiAssistant.Infrastructure.Services;

public sealed class TurnstileVerificationService : ITurnstileVerificationService
{
    private readonly HttpClient _httpClient;
    private readonly TurnstileOptions _options;

    public TurnstileVerificationService(
        HttpClient httpClient,
        IOptions<TurnstileOptions> options)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _httpClient.Timeout = TimeSpan.FromSeconds(_options.TimeoutSeconds);
    }

    public async Task<TurnstileVerificationResult> VerifyAsync(
        string token,
        string? remoteIp,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new TurnstileVerificationResult(false, "missing-token", "Turnstile verification token is required.");
        }

        if (string.IsNullOrWhiteSpace(_options.SecretKey))
        {
            return new TurnstileVerificationResult(false, "misconfigured", "Turnstile secret key is not configured.");
        }

        var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["secret"] = _options.SecretKey,
            ["response"] = token,
            ["remoteip"] = remoteIp ?? string.Empty,
        });

        try
        {
            using var response = await _httpClient.PostAsync(_options.VerificationUrl, content, cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return new TurnstileVerificationResult(false, "verification-request-failed",
                    $"Turnstile verification request failed with status {response.StatusCode}.");
            }

            var result = await response.Content.ReadFromJsonAsync<TurnstileVerifyResponse>(cancellationToken: cancellationToken).ConfigureAwait(false);

            if (result is null || !result.Success)
            {
                var codes = result is not null ? string.Join(", ", result.ErrorCodes ?? Array.Empty<string>()) : "unknown";
                return new TurnstileVerificationResult(false, "invalid-token", $"Turnstile token verification failed: {codes}.");
            }

            var allowedHostnames = _options.GetAllowedHostnames();
            if (allowedHostnames.Count > 0 &&
                !string.IsNullOrWhiteSpace(result.Hostname) &&
                !allowedHostnames.Contains(result.Hostname))
            {
                return new TurnstileVerificationResult(false, "invalid-hostname",
                    $"Turnstile token was issued for an untrusted hostname ({result.Hostname}).");
            }

            return new TurnstileVerificationResult(true);
        }
        catch (OperationCanceledException)
        {
            return new TurnstileVerificationResult(false, "verification-timeout", "Turnstile verification timed out.");
        }
        catch (HttpRequestException ex)
        {
            return new TurnstileVerificationResult(false, "verification-request-failed",
                $"Turnstile verification request failed: {ex.Message}.");
        }
        catch (Exception ex)
        {
            return new TurnstileVerificationResult(false, "verification-error",
                $"Turnstile verification encountered an error: {ex.Message}.");
        }
    }

    private sealed class TurnstileVerifyResponse
    {
        public bool Success { get; set; }
        public string[]? ErrorCodes { get; set; }
        public string? ChallengeTs { get; set; }
        public string? Hostname { get; set; }
    }
}
