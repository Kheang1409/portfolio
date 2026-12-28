using System.Net;
using FluentAssertions;
using KaiAssistant.API.Middleware;
using Microsoft.AspNetCore.Http;
using Moq;
using Xunit;

namespace KaiAssistant.Tests.Payments;

public sealed class RateLimitingSecurityTests
{
    // ── X-Forwarded-For spoofing protection ─────────────────────────────
    // ResolveClientIdentity no longer parses X-Forwarded-For directly. X-Forwarded-For
    // is handled by UseForwardedHeaders (registered before this middleware) which
    // validates the header against KnownProxies and sets Connection.RemoteIpAddress to
    // the proxy-appended value. ResolveClientIdentity reads RemoteIpAddress only, so a
    // client-spoofed X-Forwarded-For cannot influence rate limiting identity.

    [Fact]
    public void ResolveClientIdentity_IgnoresSpoofedXForwardedFor_UsesRemoteIpAddress()
    {
        // A client can prepend any value to X-Forwarded-For, but UseForwardedHeaders
        // (with KnownProxies) strips untrusted entries before this middleware runs.
        // ResolveClientIdentity sees only the validated RemoteIpAddress.
        var context = new DefaultHttpContext();
        context.Request.Headers["X-Forwarded-For"] = "spoofed-ip, 203.0.113.42";
        context.Connection.RemoteIpAddress = IPAddress.Parse("10.0.0.5");

        var identity = RedisRateLimitingMiddleware.ResolveClientIdentity(context);

        identity.Should().Be("ip:10.0.0.5");
    }

    [Fact]
    public void ResolveClientIdentity_NoForwardingHeaders_UsesRemoteIp()
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("10.0.0.5");

        var identity = RedisRateLimitingMiddleware.ResolveClientIdentity(context);

        identity.Should().Be("ip:10.0.0.5");
    }

    [Fact]
    public void ResolveClientIdentity_XApiKeyTakesPrecedenceOverRemoteIp()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["X-Api-Key"] = "key-123";
        context.Request.Headers["X-Forwarded-For"] = "spoofed, 203.0.113.42";
        context.Connection.RemoteIpAddress = IPAddress.Parse("10.0.0.5");

        var identity = RedisRateLimitingMiddleware.ResolveClientIdentity(context);

        identity.Should().Be("api:key-123");
    }

    [Fact]
    public void ResolveClientIdentity_EmptyXForwardedFor_UsesRemoteIp()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["X-Forwarded-For"] = "";
        context.Connection.RemoteIpAddress = IPAddress.Parse("10.0.0.6");

        var identity = RedisRateLimitingMiddleware.ResolveClientIdentity(context);

        identity.Should().Be("ip:10.0.0.6");
    }

    [Fact]
    public void ResolveClientIdentity_MultipleSpoofedXForwardedForEntries_StillUsesRemoteIp()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["X-Forwarded-For"] = "1.2.3.4, 5.6.7.8, 9.10.11.12";
        context.Connection.RemoteIpAddress = IPAddress.Parse("10.0.0.9");

        var identity = RedisRateLimitingMiddleware.ResolveClientIdentity(context);

        identity.Should().Be("ip:10.0.0.9");
    }

    [Fact]
    public void ResolveClientIdentity_MissingRemoteIpAddress_ReturnsIpUnknown()
    {
        var context = new DefaultHttpContext();
        // No RemoteIpAddress and no X-Forwarded-For parsing — falls back to "unknown".
        var identity = RedisRateLimitingMiddleware.ResolveClientIdentity(context);

        identity.Should().Be("ip:unknown");
    }
}
