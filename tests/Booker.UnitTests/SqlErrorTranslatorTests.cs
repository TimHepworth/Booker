using Booker.Domain.Exceptions;
using Booker.Infrastructure.Data;

namespace Booker.UnitTests;

public sealed class SqlErrorTranslatorTests
{
    private static readonly StoredProcedure Procedure = new("dbo.KB_SP_Test_Translate");
    private static readonly Exception Original = new InvalidOperationException("original");

    [Fact]
    public void Business_errors_map_to_domain_exceptions()
    {
        Assert.IsType<TenantAccessDeniedException>(SqlErrorTranslator.Translate(50403, "x", Original, Procedure));
        Assert.IsType<NotFoundException>(SqlErrorTranslator.Translate(50404, "x", Original, Procedure));
        Assert.IsType<ConcurrencyConflictException>(SqlErrorTranslator.Translate(50409, "x", Original, Procedure));
        Assert.IsType<ImmutableRecordException>(SqlErrorTranslator.Translate(50410, "x", Original, Procedure));
    }

    [Fact]
    public void Validation_errors_carry_their_reason_code()
    {
        var ex = Assert.IsType<DomainValidationException>(SqlErrorTranslator.Translate(50400, "SlugUnavailable", Original, Procedure));
        Assert.Equal("SlugUnavailable", ex.ReasonCode);
    }

    [Fact]
    public void Free_text_validation_messages_are_not_used_as_reason_codes()
    {
        var ex = Assert.IsType<DomainValidationException>(SqlErrorTranslator.Translate(50400, "Something odd; with spaces", Original, Procedure));
        Assert.Equal("ValidationFailed", ex.ReasonCode);
    }

    [Fact]
    public void Unique_violations_report_the_constraint()
    {
        var ex = Assert.IsType<DuplicateKeyException>(SqlErrorTranslator.Translate(
            2627, "Violation of UNIQUE KEY constraint 'UQ_KB_Users_NormalizedUserName'. Cannot insert duplicate key.", Original, Procedure));
        Assert.Equal("UQ_KB_Users_NormalizedUserName", ex.ConstraintName);
    }

    [Fact]
    public void Unknown_errors_keep_the_original_exception_and_hide_details()
    {
        var ex = Assert.IsType<DataAccessException>(SqlErrorTranslator.Translate(208, "Invalid object name 'x'.", Original, Procedure));
        Assert.Same(Original, ex.InnerException);
        Assert.DoesNotContain("Invalid object", ex.Message, StringComparison.Ordinal);
        Assert.Equal(Procedure.Name, ex.Procedure);
    }
}
