namespace Booker.Application.Templates;

/// <summary>
/// One problem with a template, as a JSON path and a stable code (TEMPLATE_SCHEMA §4). The future Template
/// Designer shows these next to the field; <see cref="Detail"/> carries the offending value or a parser message.
/// </summary>
public sealed record TemplateValidationError(string Path, string Code, string? Detail = null)
{
    public override string ToString() => Detail is null ? $"{Path}: {Code}" : $"{Path}: {Code} ({Detail})";
}

public sealed class TemplateValidationResult
{
    public TemplateValidationResult(TemplateDocument? document, IReadOnlyList<TemplateValidationError> errors)
    {
        Document = document;
        Errors = errors;
    }

    /// <summary>The parsed document, or null when the JSON could not be parsed.</summary>
    public TemplateDocument? Document { get; }

    public IReadOnlyList<TemplateValidationError> Errors { get; }

    public bool IsValid => Document is not null && Errors.Count == 0;
}

public sealed class TemplateValidationException(IReadOnlyList<TemplateValidationError> errors)
    : Exception("Template is invalid: " + string.Join("; ", errors.Take(10)))
{
    public IReadOnlyList<TemplateValidationError> Errors { get; } = errors;
}
