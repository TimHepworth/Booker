using System.ComponentModel.DataAnnotations;
using Booker.Web.Localization;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using Microsoft.Extensions.Localization;

namespace Booker.Web.Infrastructure;

/// <summary>
/// Requires a checkbox to be ticked, on the server and in the browser (wwwroot/js/validation.js).
/// [Range(typeof(bool), "true", "true")] cannot be used: jQuery Validation treats it as a numeric range and
/// rejects a ticked box.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class MustBeTrueAttribute : ValidationAttribute, IClientModelValidator
{
    public override bool IsValid(object? value) => value is true;

    public void AddValidation(ClientModelValidationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var localizer = context.ActionContext.HttpContext.RequestServices.GetRequiredService<IStringLocalizer<SharedResource>>();
        var message = ErrorMessage is null ? FormatErrorMessage(context.ModelMetadata.GetDisplayName()) : localizer[ErrorMessage].Value;
        context.Attributes["data-val"] = "true";
        context.Attributes["data-val-mustbetrue"] = message;
    }
}
