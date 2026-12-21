using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Booker.Web.Controllers;

public sealed class HomeController : Controller
{
    [HttpGet("/")]
    public IActionResult Index() => View();

    [HttpGet("/industries")]
    public async Task<IActionResult> Industries([FromServices] Configuration.IndustryCatalogueReader reader, CancellationToken cancellationToken) =>
        View(await reader.ReadAsync(cancellationToken).ConfigureAwait(false));

    /// <summary>The three plans from the database, monthly or annual (spec §21, PRICING §6).</summary>
    [HttpGet("/pricing")]
    public async Task<IActionResult> Pricing(
        [FromServices] Application.Entitlements.SubscriptionService subscriptions, [FromQuery] string? interval, [FromQuery] string? currency,
        CancellationToken cancellationToken)
    {
        var plans = await subscriptions.ListPublicPlansAsync(cancellationToken).ConfigureAwait(false);
        var requested = currency?.ToUpperInvariant();
        // Prices are shown only in a currency they were set in; there is no conversion (spec §21).
        var currencyCode = requested is not null && plans.Any(p => p.Prices.Any(x => x.CurrencyCode == requested)) ? requested : "GBP";
        return View(new Models.PricingPageViewModel
        {
            Plans = plans,
            Interval = string.Equals(interval, "year", StringComparison.OrdinalIgnoreCase) ? "Year" : "Month",
            CurrencyCode = currencyCode,
        });
    }

    [HttpGet("/privacy")]
    public IActionResult Privacy() => View();

    [HttpGet("/terms")]
    public IActionResult Terms() => View();

    [HttpGet("/access-denied")]
    public IActionResult AccessDenied()
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return View();
    }

    [Route("/error")]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        _ = HttpContext.Features.Get<IExceptionHandlerPathFeature>();
        Response.StatusCode = StatusCodes.Status500InternalServerError;
        return View("Status", 500);
    }

    [Route("/status/{code:int}")]
    public IActionResult Status(int code)
    {
        Response.StatusCode = code;
        return View("Status", code);
    }
}
