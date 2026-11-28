using Azure.Messaging.ServiceBus;
using Fraud.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace Fraud.Api
{
    public static class AdminEndpoints
    {
        public static IEndpointRouteBuilder MapAdminEndpoints(this IEndpointRouteBuilder builder)
        {
            var admingroup = builder.MapGroup("/admin");

            admingroup.MapGet("/dlq", GetDeadLetterMessages);
            admingroup.MapPost("/dlq/resubmit", ResubmitDeadLetterMessages);

            return builder;
        }


        private static async Task<IResult> GetDeadLetterMessages([FromServices] ServiceBusClient serviceBusClient)
        {
            var receiver = serviceBusClient.CreateReceiver(QueueNames.Transactions, new ServiceBusReceiverOptions
            {
                SubQueue = SubQueue.DeadLetter
            });
            var messages = await receiver.ReceiveMessagesAsync(maxMessages: 30, maxWaitTime: TimeSpan.FromSeconds(10));

            return Results.Ok(messages);
        }

        private static async Task<IResult> ResubmitDeadLetterMessages([FromServices] ServiceBusClient serviceBusClient)
        {
            var receiver = serviceBusClient.CreateReceiver(QueueNames.Transactions, new ServiceBusReceiverOptions
            {
                SubQueue = SubQueue.DeadLetter
            });
            var messages = await receiver.ReceiveMessagesAsync(maxMessages: 30, maxWaitTime: TimeSpan.FromSeconds(10));
            var sender = serviceBusClient.CreateSender(QueueNames.Transactions);
            var batch = await sender.CreateMessageBatchAsync(CancellationToken.None);
            foreach (var message in messages)
            {
                batch.TryAddMessage(new ServiceBusMessage(message.Body));
            }
            await sender.SendMessagesAsync(batch);
            return Results.Ok();
        }
    }
}
