using Aspire.Hosting.Azure;

var builder = DistributedApplication.CreateBuilder(args);

IResourceBuilder<AzureServiceBusResource> serviceBus = builder.AddAzureServiceBus("ServiceBus")
                                                              .RunAsEmulator();

IResourceBuilder<AzureServiceBusQueueResource> transactionsQueue = serviceBus.AddServiceBusQueue("transactions-queue")
                                                                             .WithProperties(q =>
                                                                             {
                                                                                 q.MaxDeliveryCount = 10;
                                                                                 q.DeadLetteringOnMessageExpiration = true;
                                                                             });

IResourceBuilder<PostgresServerResource> postgres = builder.AddPostgres("Postgres")
                                                           .WithImage("pgvector/pgvector:0.8.7-pg18-trixie")
                                                           .WithVolume("fraud-postgres-data-pg18", "/var/lib/postgresql") // pg18+ keeps data in a versioned subdir
                                                           .WithLifetime(ContainerLifetime.Persistent)
                                                           .WithPgWeb(c => c.WithLifetime(ContainerLifetime.Persistent))
                                                           .WithOtlpExporter();
IResourceBuilder<RedisResource> redis = builder.AddRedis("Redis")
                                               .WithRepl()
                                               .WithRedisInsight(c => c.WithLifetime(ContainerLifetime.Persistent))
                                               .WithLifetime(ContainerLifetime.Persistent)
                                               .WithOtlpExporter();

IResourceBuilder<PostgresDatabaseResource> FraudDB = postgres.AddDatabase("FraudDB");

builder.AddDotnetProject("fraud-api", "../Fraud.Api/Fraud.Api.csproj")
       .WithReference(serviceBus)
       .WithReference(redis)
       .WithOtlpExporter();

builder.AddDotnetProject("fraud-scoring", "../Fraud.Scoring/Fraud.Scoring.csproj")
       .WaitFor(serviceBus)
       .WaitFor(postgres)
       .WaitFor(FraudDB)
       .WaitFor(redis)
       .WithReference(serviceBus)
       .WithReference(FraudDB)
       .WithReference(redis)
       .WithOtlpExporter();



builder.AddDotnetProject("fraud-simulator", "../Fraud.Simulator/Fraud.Simulator.csproj")
       .WaitFor(serviceBus)
       .WaitFor(FraudDB)
       .WithReference(serviceBus)
       .WithReference(FraudDB)
       .WithOtlpExporter();

builder.Build().Run();
