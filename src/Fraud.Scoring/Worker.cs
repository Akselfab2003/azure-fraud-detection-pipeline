using Azure.Messaging.ServiceBus;
using FluentValidation;
using Fraud.Contracts;
using Fraud.Scoring.Handling;
using System.Text.Json;

namespace Fraud.Scoring
{
    public class Worker : BackgroundService
    {
        private readonly ILogger<Worker> _logger;
        private readonly ServiceBusClient _serviceBusClient;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IValidator<TransactionCreated> _validator;

        public Worker(ILogger<Worker> logger, ServiceBusClient serviceBusClient, IServiceScopeFactory scopeFactory, IValidator<TransactionCreated> validator)
        {
            _logger = logger;
            _serviceBusClient = serviceBusClient;
            _scopeFactory = scopeFactory;
            _validator = validator;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            await using ServiceBusProcessor processor = _serviceBusClient.CreateProcessor(QueueNames.Transactions, new ServiceBusProcessorOptions
            {
                MaxConcurrentCalls = 1,
                AutoCompleteMessages = false,
            });

            processor.ProcessMessageAsync += ProcessMessageAsync;
            processor.ProcessErrorAsync += ProcessErrorAsync;

            await processor.StartProcessingAsync(stoppingToken);
            try
            {
                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            finally
            {
                await processor.StopProcessingAsync(CancellationToken.None);
            }
        }

        private async Task ProcessErrorAsync(ProcessErrorEventArgs args)
        {
            _logger.LogError(args.Exception, "Error processing message: {ErrorSource}", args.ErrorSource);
            await Task.CompletedTask;
        }

        private async Task ProcessMessageAsync(ProcessMessageEventArgs args)
        {
            try
            {
                TransactionCreated? transaction = JsonSerializer.Deserialize<TransactionCreated>(args.Message.Body);

                if (transaction is null)
                {
                    await args.DeadLetterMessageAsync(args.Message, "Invalid message format", deadLetterErrorDescription: "Failed to deserialize message body", cancellationToken: CancellationToken.None);
                    return;
                }

                var ValidationResult = await _validator.ValidateAsync(transaction);

                if (ValidationResult.IsValid)
                {
                    await using var scope = _scopeFactory.CreateAsyncScope();
                    TransactionHandler _Handler = scope.ServiceProvider.GetRequiredService<TransactionHandler>();
                    await _Handler.HandleTransaction(transaction, CancellationToken.None);
                    await args.CompleteMessageAsync(args.Message, cancellationToken: CancellationToken.None);
                    return;
                }
                else
                {
                    await args.DeadLetterMessageAsync(args.Message, "Invalid message format", deadLetterErrorDescription: string.Join("; ", ValidationResult.Errors.Select(e => e.ErrorMessage)), cancellationToken: CancellationToken.None);
                }
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, "Failed to deserialize messageid:{id} ", args.Message.MessageId.ToString());
                await args.DeadLetterMessageAsync(args.Message, "Invalid message format", deadLetterErrorDescription: "Failed to deserialize message body", cancellationToken: CancellationToken.None);
            }
        }
    }
}
