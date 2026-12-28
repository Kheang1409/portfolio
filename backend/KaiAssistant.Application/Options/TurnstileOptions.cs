namespace KaiAssistant.Application.Options;

public class TurnstileOptions
{
    public const string SectionName = "Turnstile";

    public string SecretKey { get; set; } = string.Empty;
    public string SiteKey { get; set; } = string.Empty;
    public string VerificationUrl { get; set; } = "https://challenges.cloudflare.com/turnstile/v0/siteverify";
    public int TimeoutSeconds { get; set; } = 10;
    public string? AllowedHostnames { get; set; }

    /// <summary>
    /// When true, a missing or empty Turnstile secret key causes verification to fail
    /// closed (request rejected) instead of silently skipping verification.
    /// Set to true in production deployments that require Turnstile protection.
    /// Defaults to false to preserve graceful degradation for unset configurations.
    /// </summary>
    public bool EnforceVerification { get; set; }

    /// <summary>
    /// Returns the configured allowed hostnames as a trimmed, lowercased set.
    /// Empty or null means no hostname validation (allow any).
    /// </summary>
    public HashSet<string> GetAllowedHostnames()
    {
        if (string.IsNullOrWhiteSpace(AllowedHostnames))
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return new HashSet<string>(
            AllowedHostnames.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(h => h.ToLowerInvariant()),
            StringComparer.OrdinalIgnoreCase);
    }
}
