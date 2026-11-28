using System.Text.Json;
using System.Text.Json.Serialization;

namespace Smoke;

/// <summary>
/// Writes the file the portfolio page reads. It gets published: no secrets, host names or exception messages.
/// Bump <see cref="SchemaVersion"/> on any breaking change to the field names.
/// </summary>
public static class ResultsWriter
{
    private const int SchemaVersion = 1;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static async Task WriteAsync(
        string path, string runId, string environment, string commit, TimeSpan duration, Verdict verdict)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);

        var report = new
        {
            SchemaVersion,
            RunId = runId,
            Environment = environment,
            Commit = commit,
            verdict.Passed,
            DurationMs = (long)duration.TotalMilliseconds,
            verdict.Summary,
            verdict.Cases,
            verdict.Failures,
        };

        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(report, Options));
    }
}
