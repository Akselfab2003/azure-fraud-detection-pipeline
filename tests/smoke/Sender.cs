using System.Text;
using System.Text.Json;
using Azure.Messaging.ServiceBus;

namespace Smoke;

public static class Sender
{
    public const string RunIdProperty = "smokeRunId";

    /// <summary>
    /// Sends one message at a time, so the queue keeps the scenario order.
    /// <paramref name="sentAt"/> gets the first send time of each id, and keeps it if a later send fails.
    /// </summary>
    public static async Task SendAsync(
        ServiceBusClient client, string queue, string runId, IReadOnlyList<Message> messages,
        Dictionary<string, DateTimeOffset> sentAt, CancellationToken ct)
    {
        await using var sender = client.CreateSender(queue);

        foreach (var message in messages)
        {
            var body = message.Transaction is { } tx
                ? JsonSerializer.SerializeToUtf8Bytes(tx)
                : Encoding.UTF8.GetBytes("{ this is not json");

            var envelope = new ServiceBusMessage(body)
            {
                MessageId = message.MessageId,
                ContentType = "application/json",
            };
            envelope.ApplicationProperties[RunIdProperty] = runId;

            var now = DateTimeOffset.UtcNow;
            await sender.SendMessageAsync(envelope, ct);
            sentAt.TryAdd(message.MessageId, now);
        }
    }
}
