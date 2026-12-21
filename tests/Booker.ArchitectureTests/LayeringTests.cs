using System.Reflection;

namespace Booker.ArchitectureTests;

/// <summary>Clean Architecture dependency direction (ARCHITECTURE §3).</summary>
public sealed class LayeringTests
{
    private static readonly Assembly Domain = typeof(Booker.Domain.Tenancy.Tenant).Assembly;
    private static readonly Assembly Application = typeof(Booker.Application.Tenancy.TenantRegistrationService).Assembly;
    private static readonly Assembly Infrastructure = typeof(Booker.Infrastructure.Data.StoredProcedure).Assembly;

    public static TheoryData<string, string> ForbiddenReferences => new()
    {
        { "Booker.Domain", "Booker.Application" },
        { "Booker.Domain", "Booker.Infrastructure" },
        { "Booker.Domain", "Booker.Web" },
        { "Booker.Domain", "Microsoft.Data.SqlClient" },
        { "Booker.Domain", "Microsoft.AspNetCore" },
        { "Booker.Application", "Booker.Infrastructure" },
        { "Booker.Application", "Booker.Web" },
        { "Booker.Application", "Microsoft.Data.SqlClient" },
        { "Booker.Application", "Microsoft.AspNetCore" },
        { "Booker.Infrastructure", "Booker.Web" },
        { "Booker.Domain", "Stripe" },
        { "Booker.Application", "Stripe" },
    };

    [Theory]
    [MemberData(nameof(ForbiddenReferences))]
    public void Inner_layers_do_not_depend_on_outer_layers(string assembly, string forbiddenPrefix)
    {
        var subject = new[] { Domain, Application, Infrastructure }.Single(a => a.GetName().Name == assembly);
        var offending = subject.GetReferencedAssemblies().Where(r => r.Name!.StartsWith(forbiddenPrefix, StringComparison.Ordinal)).ToList();
        Assert.True(offending.Count == 0, $"{assembly} references {string.Join(", ", offending)}.");
    }

    [Fact]
    public void Web_does_not_reference_SqlClient_directly()
    {
        var web = typeof(Program).Assembly;
        Assert.DoesNotContain(web.GetReferencedAssemblies(), r => r.Name == "Microsoft.Data.SqlClient");
    }

    [Fact]
    public void Entity_Framework_is_not_used()
    {
        var offenders = Source.Files(".", "*.csproj").Append(Path.Combine(Source.Root, "Directory.Packages.props"))
            .Where(f => File.ReadAllText(f).Contains("EntityFramework", StringComparison.OrdinalIgnoreCase))
            .Select(Source.Relative)
            .ToList();
        Assert.True(offenders.Count == 0, "Entity Framework referenced in: " + string.Join(", ", offenders));

        foreach (var assembly in new[] { Domain, Application, Infrastructure, typeof(Program).Assembly })
        {
            Assert.DoesNotContain(assembly.GetReferencedAssemblies(), r => r.Name!.Contains("EntityFramework", StringComparison.Ordinal));
        }
    }
}
