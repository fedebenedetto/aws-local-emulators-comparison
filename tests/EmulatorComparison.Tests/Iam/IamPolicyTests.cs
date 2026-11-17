using System.Net;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using EmulatorComparison.Tests.Constants;
using EmulatorComparison.Tests.Infrastructure;

namespace EmulatorComparison.Tests.Iam;

[Collection(EmulatorConstants.CollectionName)]
public sealed class IamPolicyTests(EmulatorFixture fixture)
{
    private const string AllowSqsPolicy =
        """{"Version":"2012-10-17","Statement":[{"Effect":"Allow","Action":"sqs:*","Resource":"*"}]}""";

    private const string DenySqsPolicy =
        """{"Version":"2012-10-17","Statement":[{"Effect":"Deny","Action":"sqs:*","Resource":"*"}]}""";

    private const string SqsPolicyName = "sqs-policy";

    private readonly EmulatorClients _clients = fixture.Clients;
    private readonly IAmazonIdentityManagementService _iam = fixture.Clients.Iam();

    [Fact]
    public async Task UserWithAllowPolicy_CanListQueues()
    {
        // Arrange
        var credentials = await CreateUserWithPolicyAsync(AllowSqsPolicy);
        var sqs = _clients.Sqs(credentials);

        // Act
        var response = await sqs.ListQueuesAsync(new ListQueuesRequest());

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.HttpStatusCode);
    }

    [Fact]
    public async Task UserWithDenyPolicy_IsDeniedOnListQueues()
    {
        // Arrange
        var credentials = await CreateUserWithPolicyAsync(DenySqsPolicy);
        var sqs = _clients.Sqs(credentials);

        // Act
        var exception = await Assert.ThrowsAnyAsync<AmazonSQSException>(() =>
            sqs.ListQueuesAsync(new ListQueuesRequest()));

        // Assert
        Assert.Contains(AwsErrorCodes.AccessDenied, exception.ErrorCode);
    }

    private async Task<AWSCredentials> CreateUserWithPolicyAsync(string policyDocument)
    {
        var userName = EmulatorFixture.UniqueName(ResourceNames.UserPrefix);
        await _iam.CreateUserAsync(new CreateUserRequest { UserName = userName });
        await _iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = userName,
            PolicyName = SqsPolicyName,
            PolicyDocument = policyDocument,
        });
        var key = await _iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName });

        return new BasicAWSCredentials(key.AccessKey.AccessKeyId, key.AccessKey.SecretAccessKey);
    }
}
