namespace Booker.UnitTests.Templates;

public sealed class SeedTemplateTests
{
    [Theory]
    [InlineData("salon.treatment.v1.json")]
    [InlineData("education.lessons.v1.json")]
    public void Seed_template_is_valid(string file)
    {
        var json = File.ReadAllText(Path.Combine(TemplateTestData.TemplatesFolder, file));

        var result = TemplateTestData.Validator().Validate(json);

        Assert.True(result.IsValid, string.Join(Environment.NewLine, result.Errors));
    }

    [Fact]
    public void Every_seed_template_file_name_matches_its_code_and_version()
    {
        var validator = TemplateTestData.Validator();
        foreach (var path in Directory.GetFiles(TemplateTestData.TemplatesFolder, "*.json"))
        {
            var document = validator.Validate(File.ReadAllText(path)).Document;
            Assert.NotNull(document);
            Assert.Equal($"{document.Template.Code}.v{document.Template.Version}.json", Path.GetFileName(path));
        }
    }
}
