using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Amazon.IdentityManagement;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.SecretsManager;
using Amazon.SQS;

namespace EmulatorComparison.Tests.Infrastructure;

public sealed class EmulatorClients(EmulatorSettings settings, X509Certificate2? caRoot)
{
    public EmulatorSettings Settings => settings;

    public static async Task<EmulatorClients> CreateAsync(EmulatorSettings settings)
    {
        if (settings.CaFile is null)
        {
            return new EmulatorClients(settings, null);
        }

        var pem = await File.ReadAllTextAsync(settings.CaFile);

        return new EmulatorClients(settings, X509Certificate2.CreateFromPem(pem));
    }

    public IAmazonSQS Sqs(AWSCredentials? credentials = null) =>
        new AmazonSQSClient(credentials ?? settings.Credentials, Configure(new AmazonSQSConfig()));

    public IAmazonS3 S3() =>
        new AmazonS3Client(settings.Credentials, Configure(new AmazonS3Config { ForcePathStyle = true }));

    public IAmazonSecretsManager SecretsManager() =>
        new AmazonSecretsManagerClient(settings.Credentials, Configure(new AmazonSecretsManagerConfig()));

    public IAmazonIdentityManagementService Iam() =>
        new AmazonIdentityManagementServiceClient(
            settings.Credentials,
            Configure(new AmazonIdentityManagementServiceConfig()));

    public HttpClient RawHttpClient() => new(CreateHandler(caRoot), disposeHandler: true);

    private T Configure<T>(T config) where T : ClientConfig
    {
        config.ServiceURL = settings.EndpointUrl;
        config.AuthenticationRegion = settings.Region;
        config.MaxErrorRetry = 0;
        if (caRoot is not null)
        {
            config.HttpClientFactory = new CustomCaHttpClientFactory(caRoot);
        }

        return config;
    }

    private static HttpMessageHandler CreateHandler(X509Certificate2? root)
    {
        var handler = new SocketsHttpHandler();
        if (root is null)
        {
            return handler;
        }

        handler.SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, errors) =>
            ValidateAgainstRoot(root, certificate, errors);

        return handler;
    }

    private static bool ValidateAgainstRoot(
        X509Certificate2 root,
        X509Certificate? certificate,
        SslPolicyErrors errors)
    {
        if (errors == SslPolicyErrors.None)
        {
            return true;
        }

        if (certificate is null)
        {
            return false;
        }

        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(root);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;

        return chain.Build(new X509Certificate2(certificate));
    }

    private sealed class CustomCaHttpClientFactory(X509Certificate2 root) : HttpClientFactory
    {
        public override HttpClient CreateHttpClient(IClientConfig clientConfig) =>
            new(CreateHandler(root), disposeHandler: true);
    }
}
