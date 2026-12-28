using KaiAssistant.Application.Contacts.Commands;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using System.Net;

namespace KaiAssistant.API.Controllers;

[ApiController]
[Route("api/contacts")]
public class ContactController : ControllerBase
{
    private readonly IMediator _mediator;
    private readonly ILogger<ContactController> _logger;
    public ContactController(IMediator mediator, ILogger<ContactController> logger)
    {
        _mediator = mediator;
        _logger = logger;
    }

    [HttpPost]
    public async Task<IActionResult> SendMessage([FromBody] ContactCommand command, CancellationToken cancellationToken)
    {
        if (command is null)
        {
            _logger.LogWarning("ContactCommand received null payload.");
            return StatusCode((int)HttpStatusCode.BadRequest, new { error = "Invalid contact request." });
        }

        command = command with { ClientIp = contextIp(HttpContext) };

        _logger.LogInformation("Processing contact submission from {Email}.", command.Email);
        await _mediator.Send(command, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Contact submission processed successfully for {Email}.", command.Email);
        return Ok(new { message = "Message received. We will get back to you soon." });
    }

    private static string? contextIp(HttpContext context) =>
        context.Connection.RemoteIpAddress?.ToString();
}
