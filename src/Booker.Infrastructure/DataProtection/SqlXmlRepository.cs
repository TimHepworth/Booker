using System.Xml.Linq;
using Booker.Infrastructure.Data;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.Infrastructure.DataProtection;

/// <summary>
/// Persists the ASP.NET Core data protection key ring in SQL Server through KB_SP_ procedures
/// (ADR-009), so cookies survive restarts and work across instances. IXmlRepository is
/// synchronous by design; it is only called at start-up and on key rotation.
/// </summary>
public sealed class SqlXmlRepository(IServiceScopeFactory scopeFactory) : IXmlRepository
{
    public IReadOnlyCollection<XElement> GetAllElements()
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IDatabaseExecutor>();
        var rows = db.QueryAsync(KbProcedures.DataProtectionKey.List, r => r.GetString("XmlData"))
            .GetAwaiter().GetResult();
        return rows.Select(xml => XElement.Parse(xml)).ToList();
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        ArgumentNullException.ThrowIfNull(element);
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IDatabaseExecutor>();
        db.ExecuteNonQueryAsync(
                KbProcedures.DataProtectionKey.Store,
                new ParameterBuilder()
                    .NVarChar("@FriendlyName", friendlyName, 256)
                    .NVarChar("@XmlData", element.ToString(SaveOptions.DisableFormatting), -1))
            .GetAwaiter().GetResult();
    }
}
