namespace Booker.Infrastructure.Data;

public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>Connection string for the application login (member of kb_app_executor only).</summary>
    public string ConnectionString { get; set; } = string.Empty;

    /// <summary>Default command timeout in seconds.</summary>
    public int CommandTimeoutSeconds { get; set; } = 30;
}
