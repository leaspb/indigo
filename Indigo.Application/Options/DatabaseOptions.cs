namespace Indigo.Application.Options;

public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    public string ConnectionString { get; init; } = string.Empty;

    public int RetentionDays { get; init; } = 7;
}
