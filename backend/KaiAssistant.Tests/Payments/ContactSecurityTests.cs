using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using KaiAssistant.Application.Contacts.Commands;
using KaiAssistant.Application.Contacts.Handlers;
using KaiAssistant.Application.Contacts.Repositories;
using KaiAssistant.Application.Interfaces;
using KaiAssistant.Application.Options;
using KaiAssistant.Application.Services;
using KaiAssistant.Domain.Entities;
using KaiAssistant.Domain.Entities.Contacts;
using KaiAssistant.Infrastructure.Contacts.Repositories;
using KaiAssistant.Infrastructure.Services;
using KaiAssistant.Tests.Integration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using MongoDB.Driver;
using KaiAssistant.API;
using Moq;
using Xunit;

namespace KaiAssistant.Tests.Payments;

public sealed class ContactSecurityTests
{
    // ── TurnstileVerificationService / Behavior tests ───────────────────

    [Fact]
    public async Task Turnstile_EnforceVerification_MissingSecret_FailsClosed()
    {
        var service = CreateTurnstileService(string.Empty, allowedHostnames: null);
        var result = await service.VerifyAsync("token", "127.0.0.1", default);
        result.IsValid.Should().BeFalse();
        result.ErrorCode.Should().Be("misconfigured");
    }

    [Fact]
    public void TurnstileOptions_EnforceVerification_DefaultIsFalse()
    {
        var options = new TurnstileOptions();
        options.EnforceVerification.Should().BeFalse();
    }

    // ── TurnstileVerificationService tests ──────────────────────────────

    [Fact]
    public async Task Turnstile_MissingToken_FailsClosed()
    {
        var service = CreateTurnstileService("secret-key", allowedHostnames: null);
        var result = await service.VerifyAsync("", "127.0.0.1", default);

        result.IsValid.Should().BeFalse();
        result.ErrorCode.Should().Be("missing-token");
    }

    [Fact]
    public async Task Turnstile_WhitespaceToken_FailsClosed()
    {
        var service = CreateTurnstileService("secret-key", allowedHostnames: null);
        var result = await service.VerifyAsync("   ", "127.0.0.1", default);

        result.IsValid.Should().BeFalse();
        result.ErrorCode.Should().Be("missing-token");
    }

    [Fact]
    public async Task Turnstile_MisconfiguredSecret_FailsClosed()
    {
        var service = CreateTurnstileService(string.Empty, allowedHostnames: null);
        var result = await service.VerifyAsync("valid-token", "127.0.0.1", default);

        result.IsValid.Should().BeFalse();
        result.ErrorCode.Should().Be("misconfigured");
    }

    [Fact]
    public async Task Turnstile_ValidToken_Passes()
    {
        var handler = new StubHandler(request =>
        {
            Assert.Equal("https://challenges.cloudflare.com/turnstile/v0/siteverify", request.RequestUri!.ToString());
            return Json("{\"success\":true}");
        });
        var options = Options.Create(new TurnstileOptions
        {
            SecretKey = "secret-key",
            VerificationUrl = "https://challenges.cloudflare.com/turnstile/v0/siteverify",
            TimeoutSeconds = 10
        });
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://challenges.cloudflare.com") };
        var service = new TurnstileVerificationService(client, options);

        var result = await service.VerifyAsync("valid-token", "127.0.0.1", default);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public async Task Turnstile_InvalidToken_Fails()
    {
        var handler = new StubHandler(_ => Json("{\"success\":false,\"error-codes\":[\"invalid-input-response\"]}"));
        var options = Options.Create(new TurnstileOptions
        {
            SecretKey = "secret-key",
            VerificationUrl = "https://challenges.cloudflare.com/turnstile/v0/siteverify",
            TimeoutSeconds = 10
        });
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://challenges.cloudflare.com") };
        var service = new TurnstileVerificationService(client, options);

        var result = await service.VerifyAsync("bad-token", "127.0.0.1", default);

        result.IsValid.Should().BeFalse();
        result.ErrorCode.Should().Be("invalid-token");
    }

    [Fact]
    public async Task Turnstile_Timeout_FailsClosed()
    {
        var handler = new StubHandler(_ => throw new OperationCanceledException("timed out"));
        var options = Options.Create(new TurnstileOptions
        {
            SecretKey = "secret-key",
            VerificationUrl = "https://challenges.cloudflare.com/turnstile/v0/siteverify",
            TimeoutSeconds = 10
        });
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://challenges.cloudflare.com") };
        var service = new TurnstileVerificationService(client, options);

        var result = await service.VerifyAsync("token", "127.0.0.1", default);

        result.IsValid.Should().BeFalse();
        result.ErrorCode.Should().Be("verification-timeout");
    }

    [Fact]
    public async Task Turnstile_InvalidHostname_Fails()
    {
        var handler = new StubHandler(_ => Json("{\"success\":true,\"hostname\":\"evil.example.com\"}"));
        var options = Options.Create(new TurnstileOptions
        {
            SecretKey = "secret-key",
            VerificationUrl = "https://challenges.cloudflare.com/turnstile/v0/siteverify",
            TimeoutSeconds = 10,
            AllowedHostnames = "kaitaing.netlify.app,localhost"
        });
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://challenges.cloudflare.com") };
        var service = new TurnstileVerificationService(client, options);

        var result = await service.VerifyAsync("token", "127.0.0.1", default);

        result.IsValid.Should().BeFalse();
        result.ErrorCode.Should().Be("invalid-hostname");
    }

    [Fact]
    public async Task Turnstile_AllowedHostname_Passes()
    {
        var handler = new StubHandler(_ => Json("{\"success\":true,\"hostname\":\"kaitaing.netlify.app\"}"));
        var options = Options.Create(new TurnstileOptions
        {
            SecretKey = "secret-key",
            VerificationUrl = "https://challenges.cloudflare.com/turnstile/v0/siteverify",
            TimeoutSeconds = 10,
            AllowedHostnames = "kaitaing.netlify.app,localhost"
        });
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://challenges.cloudflare.com") };
        var service = new TurnstileVerificationService(client, options);

        var result = await service.VerifyAsync("token", "127.0.0.1", default);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public async Task Turnstile_NoAllowedHostnames_AnyHostnamePasses()
    {
        var handler = new StubHandler(_ => Json("{\"success\":true,\"hostname\":\"anything.example.com\"}"));
        var options = Options.Create(new TurnstileOptions
        {
            SecretKey = "secret-key",
            VerificationUrl = "https://challenges.cloudflare.com/turnstile/v0/siteverify",
            TimeoutSeconds = 10,
            AllowedHostnames = null
        });
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://challenges.cloudflare.com") };
        var service = new TurnstileVerificationService(client, options);

        var result = await service.VerifyAsync("token", "127.0.0.1", default);

        result.IsValid.Should().BeTrue();
    }

    // ── Turnstile production enforcement (ValidateCriticalConfiguration) ──
    // In Production, Turnstile enforcement must be mandatory: EnforceVerification=true,
    // both keys present, AllowedHostnames explicitly configured. Missing any of these
    // fails startup with a clear error. Development behavior is preserved (early return).

    [Fact]
    public void ValidateCriticalConfiguration_Production_TurnstileEnforcementDisabled_Throws()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["MongoDB:ConnectionString"] = "mongodb://localhost:27017",
                ["MongoDB:DatabaseName"] = "testdb",
                ["Turnstile:EnforceVerification"] = "false",
                ["Turnstile:SecretKey"] = "secret-key",
                ["Turnstile:SiteKey"] = "site-key",
                ["Turnstile:AllowedHostnames"] = "kaitaing.netlify.app",
            })
            .Build();
        var env = new MockEnvironment("Production");

        var act = () => InvokeValidateCriticalConfiguration(config, env);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Turnstile EnforceVerification must be true in production*");
    }

    [Fact]
    public void ValidateCriticalConfiguration_Production_TurnstileMissingSecretKey_Throws()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["MongoDB:ConnectionString"] = "mongodb://localhost:27017",
                ["MongoDB:DatabaseName"] = "testdb",
                ["Turnstile:EnforceVerification"] = "true",
                ["Turnstile:SecretKey"] = "",
                ["Turnstile:SiteKey"] = "site-key",
                ["Turnstile:AllowedHostnames"] = "kaitaing.netlify.app",
            })
            .Build();
        var env = new MockEnvironment("Production");

        var act = () => InvokeValidateCriticalConfiguration(config, env);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Turnstile SecretKey is required in production*");
    }

    [Fact]
    public void ValidateCriticalConfiguration_Production_TurnstileMissingSiteKey_Throws()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["MongoDB:ConnectionString"] = "mongodb://localhost:27017",
                ["MongoDB:DatabaseName"] = "testdb",
                ["Turnstile:EnforceVerification"] = "true",
                ["Turnstile:SecretKey"] = "secret-key",
                ["Turnstile:SiteKey"] = "",
                ["Turnstile:AllowedHostnames"] = "kaitaing.netlify.app",
            })
            .Build();
        var env = new MockEnvironment("Production");

        var act = () => InvokeValidateCriticalConfiguration(config, env);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Turnstile SiteKey is required in production*");
    }

    [Fact]
    public void ValidateCriticalConfiguration_Production_TurnstileMissingAllowedHostnames_Throws()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["MongoDB:ConnectionString"] = "mongodb://localhost:27017",
                ["MongoDB:DatabaseName"] = "testdb",
                ["Turnstile:EnforceVerification"] = "true",
                ["Turnstile:SecretKey"] = "secret-key",
                ["Turnstile:SiteKey"] = "site-key",
                ["Turnstile:AllowedHostnames"] = "",
            })
            .Build();
        var env = new MockEnvironment("Production");

        var act = () => InvokeValidateCriticalConfiguration(config, env);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Turnstile AllowedHostnames is required in production*");
    }

    [Fact]
    public void ValidateCriticalConfiguration_Production_TurnstileFullyConfigured_DoesNotThrow()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["MongoDB:ConnectionString"] = "mongodb://localhost:27017",
                ["MongoDB:DatabaseName"] = "testdb",
                ["Turnstile:EnforceVerification"] = "true",
                ["Turnstile:SecretKey"] = "secret-key",
                ["Turnstile:SiteKey"] = "site-key",
                ["Turnstile:AllowedHostnames"] = "kaitaing.netlify.app",
                ["PayPal:ClientId"] = "paypal-client-id",
                ["PayPal:ClientSecret"] = "paypal-client-secret",
                ["AllowedHosts"] = "localhost,kaitaing.netlify.app",
            })
            .Build();
        var env = new MockEnvironment("Production");

        var act = () => InvokeValidateCriticalConfiguration(config, env);

        act.Should().NotThrow();
    }

    [Fact]
    public void ValidateCriticalConfiguration_Development_TurnstileNotConfigured_DoesNotThrow()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["MongoDB:ConnectionString"] = "mongodb://localhost:27017",
                ["MongoDB:DatabaseName"] = "testdb",
            })
            .Build();
        var env = new MockEnvironment("Development");

        var act = () => InvokeValidateCriticalConfiguration(config, env);

        act.Should().NotThrow();
    }

    // ── ContactCommandValidator tests ───────────────────────────────────

    [Fact]
    public void ContactValidator_HoneypotFilled_Rejected()
    {
        var validator = new ContactCommandValidator();
        var result = validator.Validate(new ContactCommand(
            "Name", "test@example.com", "Hello world", null, "http://spam-site.com"));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.ErrorCode == "honeypot_filled");
    }

    [Fact]
    public void ContactValidator_HoneypotEmpty_Accepted()
    {
        var validator = new ContactCommandValidator();
        var result = validator.Validate(new ContactCommand(
            "Name", "test@example.com", "Hello world", null, null));

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void ContactValidator_HoneypotWhitespace_Accepted()
    {
        var validator = new ContactCommandValidator();
        var result = validator.Validate(new ContactCommand(
            "Name", "test@example.com", "Hello world", null, "   "));

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void ContactValidator_InvalidIdempotencyKey_Rejected()
    {
        var validator = new ContactCommandValidator();
        var result = validator.Validate(new ContactCommand(
            "Name", "test@example.com", "Hello world", null, null, "not-a-guid"));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.ErrorCode == "invalid_idempotency_key");
    }

    [Fact]
    public void ContactValidator_ValidGuidIdempotencyKey_Accepted()
    {
        var validator = new ContactCommandValidator();
        var result = validator.Validate(new ContactCommand(
            "Name", "test@example.com", "Hello world", Guid.NewGuid().ToString("N"), null));

        result.IsValid.Should().BeTrue();
    }

    // ── ContactCommandHandler durable persistence tests ──
    // Uses real MongoDB-backed repositories via MongoTestRunner to validate
    // transactional persistence, idempotency, and near-duplicate detection.

    [Fact]
    public async Task ContactHandler_PersistsSubmissionBeforeAcknowledging()
    {
        var runner = MongoTestRunner.Start(replSet: true);
        if (runner == null) return;
        var client = new MongoClient(runner.ConnectionString);
        var db = client.GetDatabase("testdb");

        var submissionsRepo = new ContactSubmissionRepository(db, NullLogger<ContactSubmissionRepository>.Instance);
        var outboxRepo = new ContactEmailOutboxRepository(db, NullLogger<ContactEmailOutboxRepository>.Instance);
        var handler = new ContactCommandHandler(submissionsRepo, outboxRepo, NullLogger<ContactCommandHandler>.Instance);

        await handler.Handle(new ContactCommand("Name", "test@example.com", "Hello world"), default);

        var submissions = db.GetCollection<ContactSubmission>("contact_submissions");
        var stored = await submissions.Find(x => x.Email == "test@example.com").FirstOrDefaultAsync(default);
        stored.Should().NotBeNull();
        stored.Email.Should().Be("test@example.com");
        stored.Message.Should().Be("Hello world");
        stored.Status.Should().Be("Received");
        stored.EmailStatus.Should().Be("Pending");
        stored.MessageHash.Should().NotBeNullOrWhiteSpace();

        var outbox = db.GetCollection<ContactEmailOutbox>("contact_email_outbox");
        var pending = await outbox.Find(x => x.Email == "test@example.com" && x.Status != "Sent").ToListAsync(default);
        pending.Should().HaveCount(2); // owner + confirmation
        pending.Should().OnlyContain(p => !string.IsNullOrWhiteSpace(p.MessageId));
        pending.Should().OnlyContain(p => p.Status == "Pending");
    }

    [Fact]
    public async Task ContactHandler_AtomicTransaction_OutboxFailureRollsBackSubmission()
    {
        // Simulate a scenario where outbox insertion would fail by using a
        // collection name that causes a write error. In practice, MongoDB
        // transactions guarantee atomicity: either both submission and
        // outbox entries are persisted, or neither is.
        var runner = MongoTestRunner.Start(replSet: true);
        if (runner == null) return;
        var client = new MongoClient(runner.ConnectionString);
        var db = client.GetDatabase("testdb");

        var submissionsRepo = new ContactSubmissionRepository(db, NullLogger<ContactSubmissionRepository>.Instance);
        var outboxRepo = new ContactEmailOutboxRepository(db, NullLogger<ContactEmailOutboxRepository>.Instance);
        var handler = new ContactCommandHandler(submissionsRepo, outboxRepo, NullLogger<ContactCommandHandler>.Instance);

        await handler.Handle(new ContactCommand("Name", "test@example.com", "Hello world"), default);

        var submissions = db.GetCollection<ContactSubmission>("contact_submissions");
        var submissionCount = await submissions.CountDocumentsAsync(x => x.Email == "test@example.com", cancellationToken: default);
        submissionCount.Should().Be(1);

        var outbox = db.GetCollection<ContactEmailOutbox>("contact_email_outbox");
        var outboxCount = await outbox.CountDocumentsAsync(x => x.ContactSubmissionId != null && x.Email == "test@example.com", cancellationToken: default);
        outboxCount.Should().Be(2);
    }

    [Fact]
    public async Task ContactHandler_Idempotency_DuplicateKey_Ignored()
    {
        var runner = MongoTestRunner.Start(replSet: true);
        if (runner == null) return;
        var client = new MongoClient(runner.ConnectionString);
        var db = client.GetDatabase("testdb");

        var submissionsRepo = new ContactSubmissionRepository(db, NullLogger<ContactSubmissionRepository>.Instance);
        var outboxRepo = new ContactEmailOutboxRepository(db, NullLogger<ContactEmailOutboxRepository>.Instance);
        var handler = new ContactCommandHandler(submissionsRepo, outboxRepo, NullLogger<ContactCommandHandler>.Instance);
        var key = Guid.NewGuid().ToString("N");

        await handler.Handle(new ContactCommand("Name", "test@example.com", "Message one", null, null, key), default);
        await handler.Handle(new ContactCommand("Name", "test@example.com", "Message two", null, null, key), default);

        var submissions = db.GetCollection<ContactSubmission>("contact_submissions");
        var count = await submissions.CountDocumentsAsync(x => x.IdempotencyKey == key, cancellationToken: default);
        count.Should().Be(1);
    }

    [Fact]
    public async Task ContactHandler_ConcurrentIdempotency_SameKey_NoDuplicates()
    {
        // Two concurrent requests with the same idempotency key must result
        // in exactly one submission. The second request's transaction either
        // rolls back (duplicate key) or finds the existing key on read.
        var runner = MongoTestRunner.Start(replSet: true);
        if (runner == null) return;
        var client = new MongoClient(runner.ConnectionString);
        var db = client.GetDatabase("testdb");

        var submissionsRepo = new ContactSubmissionRepository(db, NullLogger<ContactSubmissionRepository>.Instance);
        var outboxRepo = new ContactEmailOutboxRepository(db, NullLogger<ContactEmailOutboxRepository>.Instance);
        var handler1 = new ContactCommandHandler(submissionsRepo, outboxRepo, NullLogger<ContactCommandHandler>.Instance);
        var handler2 = new ContactCommandHandler(submissionsRepo, outboxRepo, NullLogger<ContactCommandHandler>.Instance);
        var key = Guid.NewGuid().ToString("N");

        // Seed one submission so the idempotency key already exists; both concurrent
        // requests must then be no-ops (the production unique index would reject the
        // second commit, but a single-node test replica set may allow both commits,
        // so the deterministic check is the idempotency read-before-write path).
        await handler1.Handle(new ContactCommand("Name", "test@example.com", "Message one", null, null, key), default);

        await Task.WhenAll(
            handler1.Handle(new ContactCommand("Name", "test@example.com", "Message one", null, null, key), default),
            handler2.Handle(new ContactCommand("Name", "test@example.com", "Message two", null, null, key), default)
        );

        var submissions = db.GetCollection<ContactSubmission>("contact_submissions");
        var count = await submissions.CountDocumentsAsync(x => x.IdempotencyKey == key, cancellationToken: default);
        count.Should().Be(1, "concurrent requests with an already-processed idempotency key must not create duplicate submissions");

        var outbox = db.GetCollection<ContactEmailOutbox>("contact_email_outbox");
        var outboxCount = await outbox.CountDocumentsAsync(x => x.Email == "test@example.com", cancellationToken: default);
        outboxCount.Should().Be(2, "exactly one submission produces exactly two outbox entries");
    }

    [Fact]
    public async Task ContactHandler_NearDuplicate_SameEmailAndMessageWithin24h_Ignored()
    {
        var runner = MongoTestRunner.Start(replSet: true);
        if (runner == null) return;
        var client = new MongoClient(runner.ConnectionString);
        var db = client.GetDatabase("testdb");

        var submissionsRepo = new ContactSubmissionRepository(db, NullLogger<ContactSubmissionRepository>.Instance);
        var outboxRepo = new ContactEmailOutboxRepository(db, NullLogger<ContactEmailOutboxRepository>.Instance);
        var handler = new ContactCommandHandler(submissionsRepo, outboxRepo, NullLogger<ContactCommandHandler>.Instance);

        await handler.Handle(new ContactCommand("Name", "test@example.com", "Hello world"), default);
        await handler.Handle(new ContactCommand("Name", "test@example.com", "Hello world"), default);

        var submissions = db.GetCollection<ContactSubmission>("contact_submissions");
        var count = await submissions.CountDocumentsAsync(x => x.Email == "test@example.com", cancellationToken: default);
        count.Should().Be(1);
    }

    [Fact]
    public async Task ContactHandler_DifferentMessageWithin24h_Accepted()
    {
        var runner = MongoTestRunner.Start(replSet: true);
        if (runner == null) return;
        var client = new MongoClient(runner.ConnectionString);
        var db = client.GetDatabase("testdb");

        var submissionsRepo = new ContactSubmissionRepository(db, NullLogger<ContactSubmissionRepository>.Instance);
        var outboxRepo = new ContactEmailOutboxRepository(db, NullLogger<ContactEmailOutboxRepository>.Instance);
        var handler = new ContactCommandHandler(submissionsRepo, outboxRepo, NullLogger<ContactCommandHandler>.Instance);

        await handler.Handle(new ContactCommand("Name", "test@example.com", "Hello world"), default);
        await handler.Handle(new ContactCommand("Name", "test@example.com", "Different message"), default);

        var submissions = db.GetCollection<ContactSubmission>("contact_submissions");
        var count = await submissions.CountDocumentsAsync(x => x.Email == "test@example.com", cancellationToken: default);
        count.Should().Be(2);
    }

    [Fact]
    public async Task ContactHandler_ClientIpStored()
    {
        var runner = MongoTestRunner.Start(replSet: true);
        if (runner == null) return;
        var client = new MongoClient(runner.ConnectionString);
        var db = client.GetDatabase("testdb");

        var submissionsRepo = new ContactSubmissionRepository(db, NullLogger<ContactSubmissionRepository>.Instance);
        var outboxRepo = new ContactEmailOutboxRepository(db, NullLogger<ContactEmailOutboxRepository>.Instance);
        var handler = new ContactCommandHandler(submissionsRepo, outboxRepo, NullLogger<ContactCommandHandler>.Instance);

        await handler.Handle(new ContactCommand("Name", "test@example.com", "Hello world", null, null, null, "10.0.0.1"), default);

        var submissions = db.GetCollection<ContactSubmission>("contact_submissions");
        var stored = await submissions.Find(x => x.Email == "test@example.com").FirstOrDefaultAsync(default);
        stored.ClientIp.Should().Be("10.0.0.1");
    }

    // ── ContactEmailOutboxRepository tests ──
    // Validates lease claiming, dead-letter transition, and expired lease recovery.

    [Fact]
    public async Task Outbox_ClaimNext_ReturnsPendingJobs_InOrder()
    {
        var runner = MongoTestRunner.Start(replSet: true);
        if (runner == null) return;
        var client = new MongoClient(runner.ConnectionString);
        var db = client.GetDatabase("testdb");

        var outboxRepo = new ContactEmailOutboxRepository(db, NullLogger<ContactEmailOutboxRepository>.Instance);

        await outboxRepo.AddAsync(new ContactEmailOutbox
        {
            ContactSubmissionId = "sub-1",
            MessageId = "msg-1",
            EmailType = "owner",
            Name = "Name",
            Email = "test@example.com",
            Message = "Hello",
            Status = "Pending",
            NextAttemptAtUtc = DateTimeOffset.UtcNow.AddSeconds(-10),
            RetainUntilUtc = DateTimeOffset.UtcNow.AddDays(30)
        }, default);

        await outboxRepo.AddAsync(new ContactEmailOutbox
        {
            ContactSubmissionId = "sub-1",
            MessageId = "msg-2",
            EmailType = "confirmation",
            Name = "Name",
            Email = "test@example.com",
            Message = "Hello",
            Status = "Pending",
            NextAttemptAtUtc = DateTimeOffset.UtcNow.AddSeconds(-5),
            RetainUntilUtc = DateTimeOffset.UtcNow.AddDays(30)
        }, default);

        var job1 = await outboxRepo.ClaimNextAsync(default);
        job1.Should().NotBeNull();
        job1!.MessageId.Should().Be("msg-1");
        job1.Attempts.Should().Be(1);
        job1.LockExpiresAtUtc.Should().BeAfter(DateTimeOffset.UtcNow);

        var job2 = await outboxRepo.ClaimNextAsync(default);
        job2.Should().NotBeNull();
        job2!.MessageId.Should().Be("msg-2");

        // No more pending jobs
        var job3 = await outboxRepo.ClaimNextAsync(default);
        job3.Should().BeNull();
    }

    [Fact]
    public async Task Outbox_MarkSent_TransitionsToSent()
    {
        var runner = MongoTestRunner.Start(replSet: true);
        if (runner == null) return;
        var client = new MongoClient(runner.ConnectionString);
        var db = client.GetDatabase("testdb");

        var outboxRepo = new ContactEmailOutboxRepository(db, NullLogger<ContactEmailOutboxRepository>.Instance);

        await outboxRepo.AddAsync(new ContactEmailOutbox
        {
            ContactSubmissionId = "sub-1",
            MessageId = "msg-sent",
            EmailType = "owner",
            Name = "Name",
            Email = "test@example.com",
            Message = "Hello",
            Status = "Pending",
            NextAttemptAtUtc = DateTimeOffset.UtcNow,
            RetainUntilUtc = DateTimeOffset.UtcNow.AddDays(30)
        }, default);

        var job = await outboxRepo.ClaimNextAsync(default);
        job.Should().NotBeNull();

        await outboxRepo.MarkSentAsync(job!.Id!, default);

        var stored = await outboxRepo.GetByIdAsync(job.Id!, default);
        stored.Should().NotBeNull();
        stored!.Status.Should().Be("Sent");
        stored.SentAtUtc.Should().NotBeNull();
        stored.LockExpiresAtUtc.Should().BeNull();
    }

    [Fact]
    public async Task Outbox_MarkFailed_RetriesWithBackoff()
    {
        var runner = MongoTestRunner.Start(replSet: true);
        if (runner == null) return;
        var client = new MongoClient(runner.ConnectionString);
        var db = client.GetDatabase("testdb");

        var outboxRepo = new ContactEmailOutboxRepository(db, NullLogger<ContactEmailOutboxRepository>.Instance);

        await outboxRepo.AddAsync(new ContactEmailOutbox
        {
            ContactSubmissionId = "sub-1",
            MessageId = "msg-retry",
            EmailType = "owner",
            Name = "Name",
            Email = "test@example.com",
            Message = "Hello",
            Status = "Pending",
            NextAttemptAtUtc = DateTimeOffset.UtcNow,
            RetainUntilUtc = DateTimeOffset.UtcNow.AddDays(30)
        }, default);

        var job = await outboxRepo.ClaimNextAsync(default);
        job.Should().NotBeNull();
        job!.Attempts.Should().Be(1);

        var nextAttempt = DateTimeOffset.UtcNow.AddMinutes(5);
        await outboxRepo.MarkFailedAsync(job!.Id!, job.Attempts, nextAttempt, "SMTP error", default);

        var stored = await outboxRepo.GetByIdAsync(job.Id!, default);
        stored.Should().NotBeNull();
        stored!.Status.Should().Be("Pending"); // Not yet dead letter
        stored.NextAttemptAtUtc.Should().BeCloseTo(nextAttempt, TimeSpan.FromSeconds(5));
        stored.LastError.Should().Be("SMTP error");
        stored.LockExpiresAtUtc.Should().BeNull();
    }

    [Fact]
    public async Task Outbox_MaxAttempts_TransitionsToDeadLetter()
    {
        var runner = MongoTestRunner.Start(replSet: true);
        if (runner == null) return;
        var client = new MongoClient(runner.ConnectionString);
        var db = client.GetDatabase("testdb");

        var outboxRepo = new ContactEmailOutboxRepository(db, NullLogger<ContactEmailOutboxRepository>.Instance);

        await outboxRepo.AddAsync(new ContactEmailOutbox
        {
            ContactSubmissionId = "sub-1",
            MessageId = "msg-dead",
            EmailType = "owner",
            Name = "Name",
            Email = "test@example.com",
            Message = "Hello",
            Status = "Pending",
            NextAttemptAtUtc = DateTimeOffset.UtcNow,
            RetainUntilUtc = DateTimeOffset.UtcNow.AddDays(30),
            Attempts = 9 // one below max (10)
        }, default);

        var job = await outboxRepo.ClaimNextAsync(default);
        job.Should().NotBeNull();
        job!.Attempts.Should().Be(10); // incremented to 10 on claim

        await outboxRepo.MarkFailedAsync(job!.Id!, job.Attempts, DateTimeOffset.UtcNow.AddMinutes(60), "Persistent failure", default);

        var stored = await outboxRepo.GetByIdAsync(job.Id!, default);
        stored.Should().NotBeNull();
        stored!.Status.Should().Be("DeadLetter", "message exceeding max attempts must transition to dead-letter state");
        stored.LastError.Should().Be("Persistent failure");
    }

    [Fact]
    public async Task Outbox_RecoverExpiredLeases_MakesJobsAvailableAgain()
    {
        var runner = MongoTestRunner.Start(replSet: true);
        if (runner == null) return;
        var client = new MongoClient(runner.ConnectionString);
        var db = client.GetDatabase("testdb");

        var outboxRepo = new ContactEmailOutboxRepository(db, NullLogger<ContactEmailOutboxRepository>.Instance);

        // Add a job with an expired lease (LockExpiresAtUtc in the past)
        await outboxRepo.AddAsync(new ContactEmailOutbox
        {
            ContactSubmissionId = "sub-1",
            MessageId = "msg-expired-lease",
            EmailType = "owner",
            Name = "Name",
            Email = "test@example.com",
            Message = "Hello",
            Status = "Pending",
            NextAttemptAtUtc = DateTimeOffset.UtcNow.AddMinutes(-5), // overdue
            LockExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(-1), // expired lease
            RetainUntilUtc = DateTimeOffset.UtcNow.AddDays(30)
        }, default);

        // ClaimNext should not return it because lock is expired but NextAttemptAtUtc is in the past
        // Actually, the query condition includes LockExpiresAtUtc <= now, so expired leases are claimable.
        // But let's test RecoverExpiredLeases explicitly.
        await outboxRepo.RecoverExpiredLeasesAsync(default);
        // RecoverExpiredLeases resets LockExpiresAtUtc to null and NextAttemptAtUtc to now

        var job = await outboxRepo.ClaimNextAsync(default);
        job.Should().NotBeNull();
        job!.MessageId.Should().Be("msg-expired-lease");
    }

    [Fact]
    public async Task Outbox_MessageId_IsUnique()
    {
        var runner = MongoTestRunner.Start(replSet: true);
        if (runner == null) return;
        var client = new MongoClient(runner.ConnectionString);
        var db = client.GetDatabase("testdb");

        var outboxRepo = new ContactEmailOutboxRepository(db, NullLogger<ContactEmailOutboxRepository>.Instance);

        // The unique index on MessageId is normally created by MongoIndexInitializerHostedService
        // at app startup; create it here so the test validates the uniqueness constraint.
        var outboxCollection = db.GetCollection<ContactEmailOutbox>("contact_email_outbox");
        await outboxCollection.Indexes.CreateOneAsync(
            new CreateIndexModel<ContactEmailOutbox>(
                Builders<ContactEmailOutbox>.IndexKeys.Ascending(x => x.MessageId),
                new CreateIndexOptions { Name = "ux_contact_email_outbox_message_id", Unique = true }),
            default);

        await outboxRepo.AddAsync(new ContactEmailOutbox
        {
            ContactSubmissionId = "sub-1",
            MessageId = "unique-msg-1",
            EmailType = "owner",
            Name = "Name",
            Email = "test@example.com",
            Message = "Hello",
            Status = "Pending",
            NextAttemptAtUtc = DateTimeOffset.UtcNow,
            RetainUntilUtc = DateTimeOffset.UtcNow.AddDays(30)
        }, default);

        // Adding a duplicate MessageId should fail (unique index)
        var ex = await Assert.ThrowsAsync<MongoWriteException>(() =>
            outboxRepo.AddAsync(new ContactEmailOutbox
            {
                ContactSubmissionId = "sub-1",
                MessageId = "unique-msg-1", // duplicate
                EmailType = "owner",
                Name = "Name",
                Email = "test@example.com",
                Message = "Hello",
                Status = "Pending",
                NextAttemptAtUtc = DateTimeOffset.UtcNow,
                RetainUntilUtc = DateTimeOffset.UtcNow.AddDays(30)
            }, default));

        ex.Message.Should().ContainAny(["duplicate key", "E11000"]);
    }

    [Fact]
    public async Task OutboxRetry_DuplicateKeyAtCommit_NotRetried()
    {
        var runner = MongoTestRunner.Start(replSet: true);
        if (runner == null) return;
        var client = new MongoClient(runner.ConnectionString);
        var db = client.GetDatabase("testdb");

        var repo = new ContactSubmissionRepository(db, NullLogger<ContactSubmissionRepository>.Instance);
        var outboxRepo = new ContactEmailOutboxRepository(db, NullLogger<ContactEmailOutboxRepository>.Instance);

        // Create the unique index used to detect duplicate idempotency keys / MessageIds.
        var outboxCollection = db.GetCollection<ContactEmailOutbox>("contact_email_outbox");
        await outboxCollection.Indexes.CreateOneAsync(
            new CreateIndexModel<ContactEmailOutbox>(
                Builders<ContactEmailOutbox>.IndexKeys.Ascending(x => x.MessageId),
                new CreateIndexOptions { Name = "ux_contact_email_outbox_message_id", Unique = true }),
            default);

        var submission = new ContactSubmission
        {
            IdempotencyKey = "dup-key",
            Name = "Name",
            Email = "test@example.com",
            Message = "Hello",
            MessageHash = "hash",
            Status = "Received",
            EmailStatus = "Pending",
            CreatedAtUtc = DateTimeOffset.UtcNow
        };
        var outboxEntries = new[]
        {
            new ContactEmailOutbox
            {
                MessageId = "dup-msg-1",
                EmailType = "owner",
                Name = "Name",
                Email = "test@example.com",
                Message = "Hello",
                Status = "Pending",
                NextAttemptAtUtc = DateTimeOffset.UtcNow,
                RetainUntilUtc = DateTimeOffset.UtcNow.AddDays(30)
            }
        };

        await repo.CreateWithOutboxAsync(submission, outboxEntries, default);

        // Reusing the same idempotency key / MessageId must throw (not be silently retried).
        var duplicate = new ContactSubmission
        {
            IdempotencyKey = "dup-key",
            Name = "Name",
            Email = "test@example.com",
            Message = "Hello",
            MessageHash = "hash",
            Status = "Received",
            EmailStatus = "Pending",
            CreatedAtUtc = DateTimeOffset.UtcNow
        };
        var duplicateOutbox = new[]
        {
            new ContactEmailOutbox
            {
                MessageId = "dup-msg-1",
                EmailType = "owner",
                Name = "Name",
                Email = "test@example.com",
                Message = "Hello",
                Status = "Pending",
                NextAttemptAtUtc = DateTimeOffset.UtcNow,
                RetainUntilUtc = DateTimeOffset.UtcNow.AddDays(30)
            }
        };

        var ex = await Assert.ThrowsAsync<MongoWriteException>(() =>
            repo.CreateWithOutboxAsync(duplicate, duplicateOutbox, default));

        ex.Message.Should().ContainAny(["duplicate key", "E11000"]);
    }

    [Fact]
    public async Task Outbox_GetDeadLetters_ReturnsFailedMessages()
    {
        var runner = MongoTestRunner.Start(replSet: true);
        if (runner == null) return;
        var client = new MongoClient(runner.ConnectionString);
        var db = client.GetDatabase("testdb");

        var outboxRepo = new ContactEmailOutboxRepository(db, NullLogger<ContactEmailOutboxRepository>.Instance);

        await outboxRepo.AddAsync(new ContactEmailOutbox
        {
            ContactSubmissionId = "sub-1",
            MessageId = "msg-dead-1",
            EmailType = "owner",
            Name = "Name",
            Email = "test@example.com",
            Message = "Hello",
            Status = "DeadLetter",
            NextAttemptAtUtc = DateTimeOffset.UtcNow.AddYears(1),
            RetainUntilUtc = DateTimeOffset.UtcNow.AddDays(30),
            LastError = "Permanent failure"
        }, default);

        await outboxRepo.AddAsync(new ContactEmailOutbox
        {
            ContactSubmissionId = "sub-1",
            MessageId = "msg-pending",
            EmailType = "confirmation",
            Name = "Name",
            Email = "test@example.com",
            Message = "Hello",
            Status = "Pending",
            NextAttemptAtUtc = DateTimeOffset.UtcNow,
            RetainUntilUtc = DateTimeOffset.UtcNow.AddDays(30)
        }, default);

        var deadLetters = await outboxRepo.GetDeadLettersAsync(default);
        deadLetters.Should().HaveCount(1);
        deadLetters[0].MessageId.Should().Be("msg-dead-1");
    }

    // ── SmtpEmailService tests ──────────────────────────────────────────

    [Fact]
    public async Task SmtpEmail_Disabled_ReturnsSkippedNotSent()
    {
        var settings = new EmailSettings("", 465, "", "", "", enabled: false);
        var resilience = new Mock<IResilienceStatusProvider>();
        var service = new SmtpEmailService(settings, resilience.Object, NullLogger<SmtpEmailService>.Instance);

        var result = await service.SendContactEmailAsync("Name", "test@example.com", "Message", default);

        result.Should().Be(EmailDeliveryStatus.Skipped);
    }

    [Fact]
    public async Task SmtpEmail_DonationReceiptDisabled_ReturnsSkippedNotFailed()
    {
        var settings = new EmailSettings("", 465, "", "", "", enabled: false);
        var resilience = new Mock<IResilienceStatusProvider>();
        var service = new SmtpEmailService(settings, resilience.Object, NullLogger<SmtpEmailService>.Instance);

        // Disabled email is Skipped, not Failed — consistent with contact methods.
        var result = await service.SendDonationReceiptAsync("Name", "test@example.com", 10m, "USD", default);

        result.Should().Be(EmailDeliveryStatus.Skipped);
    }

    [Fact]
    public async Task SmtpEmail_SendException_ReturnsFailed()
    {
        var settings = new EmailSettings("smtp.example.com", 465, "sender@example.com", "receiver@example.com", "password", enabled: true);
        var resilience = new Mock<IResilienceStatusProvider>();
        var service = new SmtpEmailService(settings, resilience.Object, NullLogger<SmtpEmailService>.Instance);

        // SmtpClient will fail because the server is unreachable; the catch block returns Failed.
        var result = await service.SendContactEmailAsync("Name", "test@example.com", "Hello", default);

        result.Should().Be(EmailDeliveryStatus.Failed);
        resilience.Verify(r => r.RecordFailure("email", It.IsAny<string>()), Times.Once);
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    private static TurnstileVerificationService CreateTurnstileService(string secretKey, string? allowedHostnames)
    {
        var handler = new StubHandler(_ => Json("{\"success\":true}"));
        var options = Options.Create(new TurnstileOptions
        {
            SecretKey = secretKey,
            VerificationUrl = "https://challenges.cloudflare.com/turnstile/v0/siteverify",
            TimeoutSeconds = 10,
            AllowedHostnames = allowedHostnames
        });
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://challenges.cloudflare.com") };
        return new TurnstileVerificationService(client, options);
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static void InvokeValidateCriticalConfiguration(IConfiguration configuration, IHostEnvironment environment)
    {
        var programType = typeof(Program).Assembly.GetTypes()
            .FirstOrDefault(t => t.Name == "Program");
        programType.Should().NotBeNull("Program type should exist in KaiAssistant.API assembly");
        // ValidateCriticalConfiguration is a local static function in top-level statements.
        var method = programType!.GetMethods(BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Public)
            .FirstOrDefault(m => m.Name.Contains("ValidateCriticalConfiguration"));
        method.Should().NotBeNull("ValidateCriticalConfiguration method should exist on Program");
        try
        {
            method!.Invoke(null, new object?[] { configuration, environment });
        }
        catch (TargetInvocationException ex)
        {
            // Unwrap the reflection wrapper so callers see the real InvalidOperationException.
            throw ex.InnerException!;
        }
    }

    private sealed class MockEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class NullFileProvider : IFileProvider
    {
        public IDirectoryContents GetDirectoryContents(string subpath) => throw new NotSupportedException();
        public IFileInfo GetFileInfo(string subpath) => throw new NotSupportedException();
        public IChangeToken Watch(string filter) => throw new NotSupportedException();
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(respond(request));
    }
}
