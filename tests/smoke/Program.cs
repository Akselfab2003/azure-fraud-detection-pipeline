using System.Diagnostics;
using Azure.Core;
using Azure.Identity;
using Azure.Messaging.ServiceBus;
using Npgsql;
using Smoke;

const int Passed = 0, Failed = 1, PreflightFailed = 2, TimedOut = 3;

var duration = Stopwatch.StartNew();
var started = DateTimeOffset.UtcNow;
var runId = started.ToString("yyyy-MM-dd'T'HH-mm-ss'Z'");
var messages = Scenarios.Build(started);
var sentAt = new Dictionary<string, DateTimeOffset>();
var collected = new Collected();
var errors = new List<string>();
var environment = "unknown";
var stage = "preflight";
var exitCode = PreflightFailed;

try
{
    var config = Config.Load();
    environment = config.Environment;

    var credential = new DefaultAzureCredential();

    // A connection string with a key is only for the local emulator; Azure has key access disabled.
    await using var client = config.ServiceBus.Contains("Endpoint=", StringComparison.OrdinalIgnoreCase)
        ? new ServiceBusClient(config.ServiceBus)
        : new ServiceBusClient(config.ServiceBus, credential);
    await using var database = CreateDataSource(config.Database, credential);
    var collector = new Collector(client, database, config);

    // Right after a deploy the new revision may still be migrating and role assignments propagating.
    using (var limit = new CancellationTokenSource(config.Timeout))
    {
        while (true)
        {
            try
            {
                await collector.PreflightAsync(limit.Token);
                break;
            }
            catch (Exception ex) when (!limit.IsCancellationRequested)
            {
                Console.WriteLine($"Preflight not ready: {ex.Message}");
                await Task.Delay(config.PollInterval);
            }
        }
    }

    // Bounds a hung network call; the polling loop has its own timeout.
    using var run = new CancellationTokenSource(config.Timeout * 2);

    stage = "send";
    Console.WriteLine($"Run {runId}: sending {messages.Count} messages");
    await Sender.SendAsync(client, config.Queue, runId, messages, sentAt, run.Token);

    stage = "collect";
    exitCode = Failed;
    await collector.CollectAsync(
        runId,
        [.. messages.Where(m => m.Transaction is not null).Select(m => m.Transaction!.TransactionId).Distinct()],
        [.. messages.Where(m => m.Transaction is null).Select(m => m.MessageId)],
        collected,
        run.Token);

    if (collected.TimedOut)
        errors.Add($"timed out after {config.Timeout.TotalSeconds:0} s waiting for results");
}
catch (Exception ex)
{
    Console.Error.WriteLine($"{stage} failed: {ex.Message}");
    // Only the type goes into the published file; messages can hold host and user names.
    errors.Add($"{stage} failed: {ex.GetType().Name} (see the job log)");
}

// The duplicate is the only id sent twice, so the count of sends is all messages once every id went out.
var allSent = messages.All(m => sentAt.ContainsKey(m.MessageId));
var verdict = Assertions.Check(messages, allSent ? messages.Count : sentAt.Count, sentAt, collected);
verdict = verdict with { Failures = [.. errors, .. verdict.Failures] };

if (errors.Count == 0)
    exitCode = verdict.Passed ? Passed : Failed;
else if (collected.TimedOut)
    exitCode = TimedOut;

var outputPath = Config.OutputPath();
await ResultsWriter.WriteAsync(outputPath, runId, environment, Config.ShortCommit(), duration.Elapsed, verdict);

foreach (var failure in verdict.Failures)
    Console.Error.WriteLine($"FAIL {failure}");
Console.WriteLine(
    $"{(verdict.Passed ? "PASSED" : "FAILED")} in {duration.Elapsed.TotalSeconds:0.0} s, exit code {exitCode}. Results: {outputPath}");

return exitCode;

static NpgsqlDataSource CreateDataSource(string connectionString, TokenCredential credential)
{
    var builder = new NpgsqlDataSourceBuilder(connectionString);

    // No password in Azure: sign in with an Entra token, like the services do.
    if (string.IsNullOrEmpty(builder.ConnectionStringBuilder.Password))
    {
        var scope = new TokenRequestContext(["https://ossrdbms-aad.database.windows.net/.default"]);
        builder.UsePeriodicPasswordProvider(
            async (_, ct) => (await credential.GetTokenAsync(scope, ct)).Token,
            TimeSpan.FromMinutes(30),
            TimeSpan.FromSeconds(5));
    }

    return builder.Build();
}
