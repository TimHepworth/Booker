using System.Data;
using Booker.Infrastructure.Data;

namespace Booker.UnitTests;

public sealed class ParameterBuilderTests
{
    [Fact]
    public void Parameters_are_explicitly_typed_and_sized()
    {
        var builder = new ParameterBuilder()
            .Int("@TenantId", 5)
            .NVarChar("@Name", "Élan", 200)
            .Decimal("@Price", 12.5m, 19, 4)
            .Char("@Currency", "GBP", 3)
            .DateTime2("@StartUtc", new DateTime(2026, 1, 1, 9, 0, 0, DateTimeKind.Utc));

        var p = builder.Parameters;
        Assert.Equal(SqlDbType.Int, p[0].SqlDbType);
        Assert.Equal(SqlDbType.NVarChar, p[1].SqlDbType);
        Assert.Equal(200, p[1].Size);
        Assert.Equal(SqlDbType.Decimal, p[2].SqlDbType);
        Assert.Equal((byte)19, p[2].Precision);
        Assert.Equal((byte)4, p[2].Scale);
        Assert.Equal(SqlDbType.Char, p[3].SqlDbType);
        Assert.Equal(SqlDbType.DateTime2, p[4].SqlDbType);
    }

    [Fact]
    public void Null_values_become_DBNull()
    {
        var builder = new ParameterBuilder().NVarChar("@Email", null, 256).Int("@Count", null);

        Assert.All(builder.Parameters, p => Assert.Equal(DBNull.Value, p.Value));
    }

    [Fact]
    public void Values_longer_than_the_declared_size_are_rejected() =>
        Assert.Throws<ArgumentException>(() => new ParameterBuilder().NVarChar("@Name", new string('x', 11), 10));

    [Fact]
    public void Local_times_are_rejected_because_Booker_stores_UTC() =>
        Assert.Throws<ArgumentException>(() => new ParameterBuilder().DateTime2("@When", new DateTime(2026, 1, 1, 9, 0, 0, DateTimeKind.Local)));

    [Fact]
    public void Duplicate_and_unprefixed_names_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => new ParameterBuilder().Int("@A", 1).Int("@A", 2));
        Assert.Throws<ArgumentException>(() => new ParameterBuilder().Int("A", 1));
    }

    [Fact]
    public void Table_valued_parameters_must_use_KB_TT_types() =>
        Assert.Throws<ArgumentException>(() => new ParameterBuilder().Structured("@Ids", "dbo.SomeType", []));

    [Fact]
    public void IdList_builds_a_structured_parameter_and_removes_duplicates()
    {
        var builder = new ParameterBuilder().IdList("@Ids", [3, 1, 3]);

        var parameter = Assert.Single(builder.Parameters);
        Assert.Equal(SqlDbType.Structured, parameter.SqlDbType);
        Assert.Equal("dbo.KB_TT_IdList", parameter.TypeName);
        Assert.Equal(2, ((System.Collections.ICollection)parameter.Value).Count);
    }

    [Fact]
    public void Empty_table_valued_parameter_is_sent_as_null()
    {
        var builder = new ParameterBuilder().IdList("@Ids", []);

        Assert.Null(Assert.Single(builder.Parameters).Value);
    }

    [Fact]
    public void Output_parameters_are_readable_and_typed()
    {
        var builder = new ParameterBuilder().OutputBigInt("@Id");
        builder.Parameters[0].Value = 42L;

        Assert.Equal(42L, builder.GetOutput<long>("@Id"));
        Assert.Equal(ParameterDirection.Output, builder.Parameters[0].Direction);
        Assert.Throws<InvalidOperationException>(() => builder.GetOutput<long>("@Missing"));
    }
}
