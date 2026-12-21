using Booker.Infrastructure.Data;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Booker.Web.Infrastructure;

/// <summary>
/// Readiness: runs KB_SP_Health_Check as the application login, so it proves the connection string, the login's
/// EXECUTE grant and the deployed schema at once. Reports only healthy or unhealthy, never the error text.
/// </summary>
public sealed class DatabaseHealthCheck(IDatabaseExecutor db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var latest = await db.QuerySingleAsync(KbProcedures.Health.Check, r => r.GetNullableString("LatestMigration"), cancellationToken: cancellationToken).ConfigureAwait(false);
            return latest is null ? HealthCheckResult.Unhealthy("No migrations applied.") : HealthCheckResult.Healthy();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy("Database unavailable.", exception);
        }
    }
}
