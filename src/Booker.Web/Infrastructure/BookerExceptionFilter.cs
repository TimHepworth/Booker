using Booker.Domain.Exceptions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Booker.Web.Infrastructure;

/// <summary>
/// Turns the database's tenancy refusals into HTTP results: a record of another business (or one that does not exist)
/// is 404, and acting in a business the user cannot act in is 403. The response never says which it was beyond that.
/// </summary>
public sealed class BookerExceptionFilter : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Result = context.Exception switch
        {
            NotFoundException => new NotFoundResult(),
            TenantAccessDeniedException => new StatusCodeResult(StatusCodes.Status403Forbidden),
            _ => context.Result,
        };
        context.ExceptionHandled = context.Result is not null;
    }
}
