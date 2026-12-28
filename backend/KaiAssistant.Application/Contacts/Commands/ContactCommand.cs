using MediatR;
using KaiAssistant.Application.Interfaces;

namespace KaiAssistant.Application.Contacts.Commands;

public record ContactCommand(
    string Name,
    string Email,
    string Message,
    string? TurnstileToken = null,
    string? Honeypot = null,
    string? IdempotencyKey = null,
    string? ClientIp = null) : IRequest, ITurnstileVerifiableRequest;
