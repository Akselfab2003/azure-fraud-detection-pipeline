using System.Text.Json;
using Azure.Messaging.ServiceBus;
using Fraud.Contracts;
using Fraud.Data.Context;
using Fraud.Data.Repositories;
using Fraud.Scoring.Handling;
using Fraud.Scoring.Infrastructure;
using Fraud.Scoring.Scoring;
using Fraud.Scoring.Scoring.State;
using Fraud.Scoring.Validation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Fraud.Scoring.Tests.Integration;

// The real Worker against the Service Bus emulator, Postgres and Redis.
[Collection(InfraCollection.Name)]
public class PoisonMessageTests(InfraFixture infra, ServiceBusFixture serviceBus) : IClassFixture<ServiceBusFixture>
{
    [Fact]
    public async Task Poison_messages_are_dead_lettered_and_the_next_message_is_still_processed()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromMinutes(1));
        var ct = cts.Token;

        await using var client = new ServiceBusClient(serviceBus.ConnectionString);
        await using var sender = client.CreateSender(QueueNames.Transactions);

        var valid = TestData.Tx();
        var invalid = TestData.Tx(amount: -1m);
        await sender.SendMessageAsync(new ServiceBusMessage("this is not json") { MessageId = "malformed" }, ct);
        await sender.SendMessageAsync(new ServiceBusMessage(JsonSerializer.SerializeToUtf8Bytes(invalid)) { MessageId = "invalid" }, ct);
        await sender.SendMessageAsync(new ServiceBusMessage(JsonSerializer.SerializeToUtf8Bytes(valid)) { MessageId = "valid" }, ct);

        await using var services = BuildServices();
        using var worker = new Worker(
            NullLogger<Worker>.Instance,
            client,
            services.GetRequiredService<IServiceScopeFactory>(),
            new TransactionCreatedValidation());

        await worker.StartAsync(ct);
        try
        {
            // The valid message was sent last, so once it is stored the two before it have been handled.
            await WaitUntilStored(valid.TransactionId, ct);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }

        await using var deadLetters = client.CreateReceiver(QueueNames.Transactions, new ServiceBusReceiverOptions { SubQueue = SubQueue.DeadLetter });
        var dead = await deadLetters.PeekMessagesAsync(10, cancellationToken: ct);

        Assert.Equal(["invalid", "malformed"], dead.Select(m => m.MessageId).Order());
        // Our own reason, not MaxDeliveryCountExceeded: the worker rejected them instead of retrying until the limit.
        Assert.All(dead, m => Assert.Equal("Invalid message format", m.DeadLetterReason));

        await using var queue = client.CreateReceiver(QueueNames.Transactions);
        Assert.Null(await queue.PeekMessageAsync(cancellationToken: ct));
    }

    private async Task WaitUntilStored(Guid transactionId, CancellationToken ct)
    {
        while (true)
        {
            await using var db = infra.CreateDbContext();
            if (await db.Transactions.AnyAsync(t => t.Id == transactionId, ct))
                return;

            await Task.Delay(TimeSpan.FromMilliseconds(200), ct);
        }
    }

    // What TransactionHandler needs. No rules: scoring is covered elsewhere.
    private ServiceProvider BuildServices() => new ServiceCollection()
        .AddLogging()
        .AddSingleton(TestData.Clock())
        .AddSingleton(TestData.Options())
        .AddSingleton(infra.CreateCache())
        .AddScoped<FraudDbContext>(_ => infra.CreateDbContext())
        .AddScoped<ITransactionRepository, TransactionRepository>()
        .AddScoped<ICaseRepository, CaseRepository>()
        .AddScoped<IUnitOfWork, UnitOfWork>()
        .AddScoped<ICustomerStateStore, RedisCustomerStateStore>()
        .AddScoped<RiskScorer>()
        .AddScoped<CaseWriter>()
        .AddScoped<TransactionHandler>()
        .BuildServiceProvider(validateScopes: true);
}
