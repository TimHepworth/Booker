using System.Text;
using Booker.Application.Administration;
using Booker.Web.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace Booker.Web.Controllers;

/// <summary>
/// Business categories, industries and diary templates (spec §32). New industries come from template files that
/// list them, validated against TEMPLATE_SCHEMA, so the booking engine never changes (the core architectural test).
/// </summary>
public sealed class AdminCatalogController(AdministrationService administration, IStringLocalizer<SharedResource> localizer)
    : AdminControllerBase(administration, localizer)
{
    private const long MaxTemplateBytes = 512 * 1024;

    [HttpGet("/admin/industries")]
    public async Task<IActionResult> Industries(CancellationToken cancellationToken) =>
        View("~/Views/Admin/Industries.cshtml", await Administration.GetIndustriesAsync(cancellationToken).ConfigureAwait(false));

    [HttpPost("/admin/industries/{code}/active")]
    public Task<IActionResult> SetIndustryActive(string code, [FromForm] bool active, CancellationToken cancellationToken) =>
        ChangeAsync(() => Administration.SetIndustryActiveAsync(AdminUserId, code, active, cancellationToken), "Admin.Saved", "/admin/industries");

    [HttpPost("/admin/categories/{code}/active")]
    public Task<IActionResult> SetCategoryActive(string code, [FromForm] bool active, CancellationToken cancellationToken) =>
        ChangeAsync(() => Administration.SetCategoryActiveAsync(AdminUserId, code, active, cancellationToken), "Admin.Saved", "/admin/industries");

    [HttpGet("/admin/templates")]
    public async Task<IActionResult> Templates(CancellationToken cancellationToken) =>
        View("~/Views/Admin/Templates.cshtml", await Administration.GetIndustriesAsync(cancellationToken).ConfigureAwait(false));

    [HttpPost("/admin/templates/import")]
    [RequestSizeLimit(MaxTemplateBytes + 64 * 1024)]
    public async Task<IActionResult> Import(IFormFile? file, [FromForm] bool publish, CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0 || file.Length > MaxTemplateBytes)
        {
            TempData["AdminError"] = L["Error.Admin.TemplateFileRequired"].Value;
            return LocalRedirect("/admin/templates");
        }

        string json;
        using (var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8))
        {
            json = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        }

        return await ChangeAsync(() => Administration.ImportTemplateAsync(AdminUserId, json, publish, cancellationToken),
            publish ? "Admin.Templates.Published" : "Admin.Templates.Imported", "/admin/templates").ConfigureAwait(false);
    }

    [HttpPost("/admin/templates/{id:int}/publish")]
    public Task<IActionResult> Publish(int id, CancellationToken cancellationToken) =>
        ChangeAsync(() => Administration.PublishTemplateVersionAsync(AdminUserId, id, cancellationToken), "Admin.Templates.Published", "/admin/templates");

    [HttpPost("/admin/templates/{id:int}/retire")]
    public Task<IActionResult> Retire(int id, CancellationToken cancellationToken) =>
        ChangeAsync(() => Administration.RetireTemplateVersionAsync(AdminUserId, id, cancellationToken), "Admin.Templates.Retired", "/admin/templates");

    /// <summary>Downloads a version's source file, the starting point for the next version.</summary>
    [HttpGet("/admin/templates/{id:int}/export")]
    public async Task<IActionResult> Export(int id, CancellationToken cancellationToken)
    {
        var json = await Administration.ExportTemplateVersionAsync(id, cancellationToken).ConfigureAwait(false);
        return json is null ? NotFound() : File(Encoding.UTF8.GetBytes(json), "application/json", $"template-{id}.json");
    }
}
