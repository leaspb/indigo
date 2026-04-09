using Microsoft.Extensions.Logging;

namespace Indigo.Tests.Helpers;

public sealed record CapturedLogEntry(LogLevel Level, string Message);
