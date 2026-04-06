namespace Indigo.Application.Options;

public sealed class ApiOptions
{
    public const string SectionName = "Api";

    public string[] CorsOrigins { get; init; } = [];
}
