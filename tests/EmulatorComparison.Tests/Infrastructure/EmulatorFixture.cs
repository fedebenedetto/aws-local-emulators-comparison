namespace EmulatorComparison.Tests.Infrastructure;

public sealed class EmulatorFixture : IAsyncLifetime
{
    public EmulatorClients Clients { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        var settings = await EmulatorSettings.FromEnvironmentAsync();
        Clients = await EmulatorClients.CreateAsync(settings);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public static string UniqueName(string prefix) => $"{prefix}-{Guid.NewGuid():N}";
}
