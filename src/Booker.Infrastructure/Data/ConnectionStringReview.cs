using Microsoft.Data.SqlClient;

namespace Booker.Infrastructure.Data;

/// <summary>What the production readiness check needs to know about the connection string, without the web layer reading it.</summary>
public sealed record ConnectionStringReview(bool UsesSaLogin, bool TrustsAnyServerCertificate)
{
    public static ConnectionStringReview Of(string connectionString)
    {
        var builder = new SqlConnectionStringBuilder(connectionString);
        return new ConnectionStringReview(
            string.Equals(builder.UserID, "sa", StringComparison.OrdinalIgnoreCase),
            builder.TrustServerCertificate);
    }
}
