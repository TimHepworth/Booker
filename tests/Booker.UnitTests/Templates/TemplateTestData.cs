using System.Text.Json.Nodes;
using Booker.Application.Templates;
using Booker.Application.Tenancy;
using Booker.Tests.Shared;
using Microsoft.Extensions.Options;

namespace Booker.UnitTests.Templates;

internal static class TemplateTestData
{
    public static string TemplatesFolder => Path.Combine(RepositoryRoot.Find(), "database", "seed", "templates");

    public static string SalonJson => File.ReadAllText(Path.Combine(TemplatesFolder, "salon.treatment.v1.json"));

    public static string EducationJson => File.ReadAllText(Path.Combine(TemplatesFolder, "education.lessons.v1.json"));

    public static TemplateValidator Validator()
    {
        var options = new TenancyOptions();
        options.SupportedCultures.Add("en-GB");
        options.SupportedCultures.Add("fr-FR");
        return new TemplateValidator(Options.Create(options));
    }

    /// <summary>The salon template as a mutable tree, so a test can break one thing.</summary>
    public static JsonObject Salon() => JsonNode.Parse(SalonJson)!.AsObject();

    public static JsonObject Education() => JsonNode.Parse(EducationJson)!.AsObject();

    public static IReadOnlyList<string> Codes(this TemplateValidationResult result) =>
        result.Errors.Select(e => e.Code).ToList();
}
