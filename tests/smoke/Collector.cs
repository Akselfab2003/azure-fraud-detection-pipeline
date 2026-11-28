using System.Diagnostics;
using System.Text.Json;
using Azure.Messaging.ServiceBus;
using Npgsql;

namespace Smoke;

public sealed record Reason(string Code, int Points, string Detail);

/// <summary>What the pipeline stored for one transaction.</summary>
public sealed record Result(string Decision, int Alerts, IReadOnlyList<Reason> Reasons, DateTimeOffset SeenAt);

public sealed class Collected
{
    public Dictionary<Guid, Result> Results { get; } = [];

    /// <summary>Message ids from this run found on the dead-letter queue, with when they were first seen.</summary>
    public Dictionary<string, DateTimeOffset> DeadLettered { get; } = [];

    public bool TimedOut { get; set; }
}

public sealed class Collector(ServiceBusClient client, NpgsqlDataSource database, Config config)
{
    /// <summary>Fails if the database or the dead-letter queue can't be read.</summary>
    public async Task PreflightAsync(CancellationToken ct)
    {
        await using (var command = database.CreateCommand(
            "SELECT 1 FROM transactions t LEFT JOIN cases c ON c.transaction_id = t.id LIMIT 0"))
        {
            await command.ExecuteNonQueryAsync(ct);
        }

        await using var receiver = DeadLetterReceiver();
        await receiver.PeekMessageAsync(cancellationToken: ct);
    }

    /// <summary>Polls until every expected result and dead-letter message has arrived, or the timeout is hit.</summary>
    public async Task CollectAsync(
        string runId, IReadOnlyCollection<Guid> transactions, IReadOnlyCollection<string> malformed,
        Collected collected, CancellationToken ct)
    {
        var waited = Stopwatch.StartNew();

        while (true)
        {
            await ReadResultsAsync(transactions, collected, ct);
            await ReadDeadLettersAsync(runId, collected, ct);

            var allResults = transactions.All(collected.Results.ContainsKey);
            if (allResults && malformed.All(collected.DeadLettered.ContainsKey))
                return;

            if (waited.Elapsed >= config.Timeout)
            {
                // A missing dead-letter message alone is a failed assertion, not a timeout: the processor is working.
                collected.TimedOut = !allResults;
                return;
            }

            await Task.Delay(config.PollInterval, ct);
        }
    }

    private async Task ReadResultsAsync(IReadOnlyCollection<Guid> transactions, Collected collected, CancellationToken ct)
    {
        await using var command = database.CreateCommand(
            """
            SELECT t.id, t.decision, c.id, c.reasons::text
            FROM transactions t
            LEFT JOIN cases c ON c.transaction_id = t.id
            WHERE t.id = ANY($1)
            """);
        command.Parameters.Add(new NpgsqlParameter { Value = transactions.ToArray() });

        var rows = new List<(Guid Id, string Decision, bool HasCase, string? Reasons)>();
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                rows.Add((reader.GetGuid(0), reader.GetString(1), !reader.IsDBNull(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3)));
            }
        }

        foreach (var group in rows.GroupBy(r => r.Id))
        {
            var first = group.First();
            var reasons = first.Reasons is null
                ? []
                : JsonSerializer.Deserialize<List<Reason>>(first.Reasons, JsonSerializerOptions.Web) ?? [];

            var seenAt = collected.Results.TryGetValue(group.Key, out var earlier) ? earlier.SeenAt : DateTimeOffset.UtcNow;
            collected.Results[group.Key] = new Result(first.Decision, group.Count(r => r.HasCase), reasons, seenAt);
        }
    }

    // Peek only: looking must not lock or remove anything, ours or other people's.
    private async Task ReadDeadLettersAsync(string runId, Collected collected, CancellationToken ct)
    {
        await using var receiver = DeadLetterReceiver();
        long from = 0;

        while (true)
        {
            var page = await receiver.PeekMessagesAsync(100, from, ct);
            if (page.Count == 0)
                return;

            foreach (var message in page)
            {
                if (message.ApplicationProperties.TryGetValue(Sender.RunIdProperty, out var value) && runId.Equals(value))
                    collected.DeadLettered.TryAdd(message.MessageId, DateTimeOffset.UtcNow);
            }

            from = page[^1].SequenceNumber + 1;
        }
    }

    private ServiceBusReceiver DeadLetterReceiver() =>
        client.CreateReceiver(config.Queue, new ServiceBusReceiverOptions { SubQueue = SubQueue.DeadLetter });
}
