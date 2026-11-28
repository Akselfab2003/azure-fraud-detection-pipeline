using Fraud.Contracts;

namespace Smoke;

/// <summary>Everything environment-specific, read from environment variables.</summary>
public sealed record Config(
    string ServiceBus,
    string Queue,
    string Database,
    string Environment,
    string Commit,
    TimeSpan PollInterval,
    TimeSpan Timeout)
{
    public static Config Load()
    {
        return new Config(
            ServiceBus: Required("SMOKE_SERVICEBUS", "the Service Bus namespace (<name>.servicebus.windows.net)"),
            Queue: Optional("SMOKE_QUEUE", QueueNames.Transactions),
            Database: Required("SMOKE_DB", "the Postgres connection string (Host=...;Database=...;Username=...;SSL Mode=Require)"),
            Environment: Optional("SMOKE_ENVIRONMENT", "dev"),
            Commit: ShortCommit(),
            PollInterval: Seconds("SMOKE_POLL_SECONDS", 2),
            Timeout: Seconds("SMOKE_TIMEOUT_SECONDS", 60));
    }

    public static string OutputPath() =>
        Optional("SMOKE_OUTPUT", Path.Combine("tests", "smoke", "out", "results.json"));

    public static string ShortCommit()
    {
        var commit = Optional("GITHUB_SHA", "unknown");
        return commit[..Math.Min(7, commit.Length)];
    }

    private static string Required(string name, string what) =>
        System.Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"Environment variable {name} is not set. It must hold {what}.");

    private static string Optional(string name, string fallback) =>
        System.Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : fallback;

    private static TimeSpan Seconds(string name, int fallback)
    {
        var text = Optional(name, fallback.ToString());

        return int.TryParse(text, out var seconds) && seconds > 0
            ? TimeSpan.FromSeconds(seconds)
            : throw new InvalidOperationException($"Environment variable {name} must be a positive number of seconds.");
    }
}
