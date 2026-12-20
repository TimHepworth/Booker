using Booker.Infrastructure.Data;

namespace Booker.UnitTests;

public sealed class StoredProcedureTests
{
    [Theory]
    [InlineData("dbo.KB_SP_Customer_Get")]
    [InlineData("dbo.KB_SP_SmsWallet_ReserveCredits")]
    public void Accepts_schema_qualified_KB_SP_names(string name) => Assert.Equal(name, new StoredProcedure(name).Name);

    [Theory]
    [InlineData("KB_SP_Customer_Get")]
    [InlineData("dbo.sp_Customer_Get")]
    [InlineData("dbo.KB_SP_Customer")]
    [InlineData("SELECT * FROM dbo.KB_Customers")]
    [InlineData("dbo.KB_SP_Customer_Get; DROP TABLE dbo.KB_Users")]
    [InlineData("dbo.KB_SP_Customer_Get WHERE 1=1")]
    [InlineData("")]
    public void Rejects_anything_that_is_not_a_KB_SP_procedure_name(string name) =>
        Assert.Throws<ArgumentException>(() => new StoredProcedure(name));

    [Fact]
    public void Every_catalogued_procedure_is_valid()
    {
        var procedures = typeof(KbProcedures).GetNestedTypes()
            .SelectMany(t => t.GetFields())
            .Where(f => f.FieldType == typeof(StoredProcedure))
            .Select(f => (StoredProcedure)f.GetValue(null)!)
            .ToList();

        Assert.NotEmpty(procedures);
        Assert.All(procedures, p => Assert.StartsWith("dbo.KB_SP_", p.Name, StringComparison.Ordinal));
        Assert.Equal(procedures.Count, procedures.Select(p => p.Name).Distinct().Count());
    }
}
