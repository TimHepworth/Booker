using Booker.Infrastructure.Email;
using Microsoft.AspNetCore.Mvc;

namespace Booker.Web.Controllers;

/// <summary>
/// Development-only mailbox so confirmation and reset emails can be opened locally before a real
/// email provider is configured. Returns 404 outside Development.
/// </summary>
public sealed class DevMailboxController(DevelopmentMailbox mailbox, IWebHostEnvironment environment) : Controller
{
    [HttpGet("/dev/mailbox")]
    public IActionResult Index() => environment.IsDevelopment() ? View(mailbox.List()) : NotFound();

    [HttpGet("/dev/mailbox/{id:guid}")]
    public IActionResult Message(Guid id)
    {
        if (!environment.IsDevelopment())
        {
            return NotFound();
        }

        var message = mailbox.List().FirstOrDefault(m => m.Id == id);
        return message is null ? NotFound() : View(message);
    }
}
