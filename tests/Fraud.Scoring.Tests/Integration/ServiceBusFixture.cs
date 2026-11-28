using Testcontainers.ServiceBus;

namespace Fraud.Scoring.Tests.Integration;

// The Service Bus emulator (plus the SQL Server container it needs), with the same queue settings as the AppHost.
public sealed class ServiceBusFixture : IAsyncLifetime
{
    // Accepts the same EULA as the AppHost's RunAsEmulator() does for local development.
    private readonly ServiceBusContainer _serviceBus =
        new ServiceBusBuilder("mcr.microsoft.com/azure-messaging/servicebus-emulator:2.0.1")
            .WithAcceptLicenseAgreement(true)
            .WithConfig(Path.Combine(AppContext.BaseDirectory, "Integration", "servicebus-emulator.json"))
            .Build();

    public string ConnectionString => _serviceBus.GetConnectionString();

    public async ValueTask InitializeAsync() => await _serviceBus.StartAsync();

    public async ValueTask DisposeAsync() => await _serviceBus.DisposeAsync();
}
