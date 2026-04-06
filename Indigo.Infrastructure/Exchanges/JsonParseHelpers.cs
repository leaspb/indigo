using System.Globalization;

namespace Indigo.Infrastructure.Exchanges;

/// <summary>
/// Helper utilities for parsing JSON values in exchange message parsers.
/// </summary>
internal static class JsonParseHelpers
{
    /// <summary>
    /// Safely parse a decimal from a string value, handling culture-invariant format.
    /// </summary>
    /// <param name="value">The string value to parse.</param>
    /// <param name="fieldName">Field name for error messages.</param>
    /// <returns>The parsed decimal value.</returns>
    /// <exception cref="FormatException">Thrown when the value cannot be parsed.</exception>
    public static decimal ParseDecimalSafe(string? value, string fieldName = "value")
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new FormatException($"Expected a decimal string for {fieldName}, but got null or empty.");
        }

        return decimal.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Safely get a string property from a JSON element, returning null if missing.
    /// </summary>
    public static string? GetOptionalString(System.Text.Json.JsonElement element, string propertyName)
    {
        if (element.TryGetProperty(propertyName, out var prop))
        {
            return prop.GetString();
        }
        return null;
    }

    /// <summary>
    /// Safely get a required string property from a JSON element.
    /// </summary>
    /// <exception cref="FormatException">Thrown when the property is missing or empty.</exception>
    public static string GetRequiredString(System.Text.Json.JsonElement element, string propertyName, string errorMessage)
    {
        var value = GetOptionalString(element, propertyName);
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new FormatException(errorMessage);
        }
        return value;
    }
}
