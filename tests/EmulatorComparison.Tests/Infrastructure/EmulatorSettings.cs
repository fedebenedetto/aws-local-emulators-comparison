using Amazon.Runtime;
using EmulatorComparison.Tests.Constants;

namespace EmulatorComparison.Tests.Infrastructure;

public sealed record EmulatorSettings(
    string Name,
    string EndpointUrl,
    string Region,
    AWSCredentials Credentials,
    string? CaFile)
{
    public static async Task<EmulatorSettings> FromEnvironmentAsync()
    {
        var endpoint = Environment.GetEnvironmentVariable(EmulatorConstants.EndpointVariable);
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            throw new InvalidOperationException(ErrorMessages.EndpointNotSet);
        }

        var name = Environment.GetEnvironmentVariable(EmulatorConstants.NameVariable)
            ?? EmulatorConstants.UnknownEmulatorName;
        var credentialsFile = Environment.GetEnvironmentVariable(EmulatorConstants.CredentialsFileVariable);
        var caFile = Environment.GetEnvironmentVariable(EmulatorConstants.CaFileVariable);
        var credentials = await ReadCredentialsAsync(credentialsFile);

        return new EmulatorSettings(
            name,
            endpoint,
            EmulatorConstants.DefaultRegion,
            credentials,
            string.IsNullOrWhiteSpace(caFile) ? null : caFile);
    }

    private static async Task<BasicAWSCredentials> ReadCredentialsAsync(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return new BasicAWSCredentials(EmulatorConstants.DummyAccessKey, EmulatorConstants.DummySecretKey);
        }

        var lines = await File.ReadAllLinesAsync(path);
        var values = lines
            .Select(line => line.Split('=', 2))
            .Where(parts => parts.Length == 2)
            .ToDictionary(parts => parts[0].Trim(), parts => parts[1].Trim());

        return new BasicAWSCredentials(
            values[EmulatorConstants.AccessKeyIdField],
            values[EmulatorConstants.SecretAccessKeyField]);
    }
}
