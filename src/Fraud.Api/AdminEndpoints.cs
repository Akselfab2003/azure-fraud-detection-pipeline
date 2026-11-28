using Azure.Messaging.ServiceBus;
using Fraud.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace Fraud.Api
{
    public static class AdminEndpoints
    {
        private const int MaxMessages = 30;
        private static readonly TimeSpan MaxWaitTime = TimeSpan.FromSeconds(5);

        public static IEndpointRouteBuilder MapAdminEndpoints(this IEndpointRouteBuilder builder)
        {
            var admingroup = builder.MapGroup("/admin");

            admingroup.MapGet("/dlq", GetDeadLetterMessages);
            admingroup.MapPost("/dlq/resubmit", ResubmitDeadLetterMessages);

            return builder;
        }

        private static async Task<IResult> GetDeadLetterMessages([FromServices] ServiceBusClient serviceBusClient, CancellationToken cancellationToken)
        {
            await using var receiver = CreateDeadLetterReceiver(serviceBusClient);

            // Peek does not lock the messages or count as a delivery, so looking has no side effects.
            var messages = await receiver.PeekMessagesAsync(MaxMessages, cancellationToken: cancellationToken);

            return Results.Ok(messages.Select(m => new DeadLetterMessage(
                m.MessageId,
                m.Body.ToString(),
                m.DeadLetterReason,
                m.DeadLetterErrorDescription,
                m.DeliveryCount,
                m.EnqueuedTime)));
        }

        private static async Task<IResult> ResubmitDeadLetterMessages([FromServices] ServiceBusClient serviceBusClient, CancellationToken cancellationToken)
        {
            await using var receiver = CreateDeadLetterReceiver(serviceBusClient);
            await using var sender = serviceBusClient.CreateSender(QueueNames.Transactions);

            var messages = await receiver.ReceiveMessagesAsync(MaxMessages, MaxWaitTime, cancellationToken);

            foreach (var message in messages)
            {
                // The copy keeps the message id, content type and application properties.
                await sender.SendMessageAsync(new ServiceBusMessage(message), cancellationToken);

                // Completed only after the send succeeds: a crash in between sends the message twice instead of
                // losing it, and the idempotent consumer handles the duplicate. Not cancellable for the same reason.
                await receiver.CompleteMessageAsync(message, CancellationToken.None);
            }

            return Results.Ok(new { resubmitted = messages.Count });
        }

        private static ServiceBusReceiver CreateDeadLetterReceiver(ServiceBusClient serviceBusClient)
            => serviceBusClient.CreateReceiver(QueueNames.Transactions, new ServiceBusReceiverOptions
            {
                SubQueue = SubQueue.DeadLetter
            });

        private sealed record DeadLetterMessage(
            string MessageId,
            string Body,
            string? Reason,
            string? Description,
            int DeliveryCount,
            DateTimeOffset EnqueuedAt);
    }
}
