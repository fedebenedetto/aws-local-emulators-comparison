using Amazon.SecretsManager;
using Amazon.SecretsManager.Model;
using EmulatorComparison.Tests.Constants;
using EmulatorComparison.Tests.Infrastructure;

namespace EmulatorComparison.Tests.SecretsManager;

[Collection(EmulatorConstants.CollectionName)]
public sealed class SecretsManagerTests(EmulatorFixture fixture)
{
    private const string Current = "AWSCURRENT";
    private const string Previous = "AWSPREVIOUS";
    private const string Pending = "AWSPENDING";
    private const string NoErrorCode = "none";

    private readonly IAmazonSecretsManager _secrets = fixture.Clients.SecretsManager();

    [Fact]
    public async Task CreateSecret_ThenGetSecretValue_ReturnsValueAsCurrent()
    {
        // Arrange
        var name = await CreateSecretAsync("v1");

        // Act
        var value = await _secrets.GetSecretValueAsync(new GetSecretValueRequest { SecretId = name });

        // Assert
        Assert.Equal("v1", value.SecretString);
        Assert.Contains(Current, value.VersionStages);
    }

    [Fact]
    public async Task PutSecretValue_MovesOldVersionToPrevious()
    {
        // Arrange
        var name = await CreateSecretAsync("v1");

        // Act
        await _secrets.PutSecretValueAsync(new PutSecretValueRequest { SecretId = name, SecretString = "v2" });
        var current = await _secrets.GetSecretValueAsync(new GetSecretValueRequest { SecretId = name });
        var previous = await _secrets.GetSecretValueAsync(new GetSecretValueRequest
        {
            SecretId = name,
            VersionStage = Previous,
        });

        // Assert
        Assert.Equal("v2", current.SecretString);
        Assert.Equal("v1", previous.SecretString);
    }

    [Fact]
    public async Task UpdateSecret_ChangesDescriptionAndValue()
    {
        // Arrange
        var name = await CreateSecretAsync("v1");

        // Act
        await _secrets.UpdateSecretAsync(new UpdateSecretRequest
        {
            SecretId = name,
            Description = "updated",
            SecretString = "v2",
        });
        var described = await _secrets.DescribeSecretAsync(new DescribeSecretRequest { SecretId = name });
        var value = await _secrets.GetSecretValueAsync(new GetSecretValueRequest { SecretId = name });

        // Assert
        Assert.Equal("updated", described.Description);
        Assert.Equal("v2", value.SecretString);
    }

    [Fact]
    public async Task ManualRotationSteps_PendingVersionPromotedToCurrent()
    {
        // Arrange
        var name = await CreateSecretAsync("old-password");
        var currentVersion = (await _secrets.GetSecretValueAsync(new GetSecretValueRequest { SecretId = name }))
            .VersionId;
        var pending = await _secrets.PutSecretValueAsync(new PutSecretValueRequest
        {
            SecretId = name,
            SecretString = "new-password",
            VersionStages = [Pending],
        });

        // Act
        await _secrets.UpdateSecretVersionStageAsync(new UpdateSecretVersionStageRequest
        {
            SecretId = name,
            VersionStage = Current,
            MoveToVersionId = pending.VersionId,
            RemoveFromVersionId = currentVersion,
        });
        var current = await _secrets.GetSecretValueAsync(new GetSecretValueRequest { SecretId = name });
        var previous = await _secrets.GetSecretValueAsync(new GetSecretValueRequest
        {
            SecretId = name,
            VersionStage = Previous,
        });

        // Assert
        Assert.Equal("new-password", current.SecretString);
        Assert.Equal("old-password", previous.SecretString);
    }

    [Fact]
    public async Task ListSecrets_WithNameFilter_FindsSecret()
    {
        // Arrange
        var name = await CreateSecretAsync("listed");

        // Act
        var listed = await _secrets.ListSecretsAsync(new ListSecretsRequest
        {
            Filters = [new Filter { Key = FilterNameStringType.Name, Values = [name] }],
        });

        // Assert
        Assert.Contains(listed.SecretList, s => s.Name == name);
    }

    [Fact]
    public async Task CreateSecret_WithExistingName_ThrowsResourceExists()
    {
        // Arrange
        var name = await CreateSecretAsync("first");

        // Act
        var exception = await Assert.ThrowsAsync<ResourceExistsException>(() =>
            _secrets.CreateSecretAsync(new CreateSecretRequest { Name = name, SecretString = "second" }));

        // Assert
        Assert.Equal(AwsErrorCodes.ResourceExists, exception.ErrorCode);
    }

    [Fact]
    public async Task DeleteSecret_WithRecoveryWindow_BlocksReadsUntilRestored()
    {
        // Arrange
        var name = await CreateSecretAsync("recoverable");

        // Act
        await _secrets.DeleteSecretAsync(new DeleteSecretRequest { SecretId = name, RecoveryWindowInDays = 7 });
        var whileDeleted = await Assert.ThrowsAsync<InvalidRequestException>(() =>
            _secrets.GetSecretValueAsync(new GetSecretValueRequest { SecretId = name }));
        await _secrets.RestoreSecretAsync(new RestoreSecretRequest { SecretId = name });
        var restored = await _secrets.GetSecretValueAsync(new GetSecretValueRequest { SecretId = name });

        // Assert
        Assert.Equal(AwsErrorCodes.InvalidRequest, whileDeleted.ErrorCode);
        Assert.Equal("recoverable", restored.SecretString);
    }

    [Fact]
    public async Task DeleteSecret_ForceWithoutRecovery_EventuallyThrowsResourceNotFound()
    {
        // Arrange
        var name = await CreateSecretAsync("gone");

        // Act
        await _secrets.DeleteSecretAsync(new DeleteSecretRequest
        {
            SecretId = name,
            ForceDeleteWithoutRecovery = true,
        });
        var errorCode = await WaitForGetErrorCodeAsync(
            name,
            AwsErrorCodes.ResourceNotFound,
            TimeSpan.FromSeconds(10));

        // Assert
        Assert.Equal(AwsErrorCodes.ResourceNotFound, errorCode);
    }

    [Fact]
    public async Task GetSecretValue_ForUnknownSecret_ThrowsResourceNotFound()
    {
        // Arrange
        var name = EmulatorFixture.UniqueName(ResourceNames.MissingPrefix);

        // Act
        var exception = await Assert.ThrowsAsync<ResourceNotFoundException>(() =>
            _secrets.GetSecretValueAsync(new GetSecretValueRequest { SecretId = name }));

        // Assert
        Assert.Equal(AwsErrorCodes.ResourceNotFound, exception.ErrorCode);
    }

    private async Task<string> WaitForGetErrorCodeAsync(string name, string expectedCode, TimeSpan timeout)
    {
        var lastCode = NoErrorCode;
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                await _secrets.GetSecretValueAsync(new GetSecretValueRequest { SecretId = name });
                lastCode = NoErrorCode;
            }
            catch (AmazonSecretsManagerException exception)
            {
                lastCode = exception.ErrorCode;
                if (lastCode == expectedCode)
                {
                    return lastCode;
                }
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500));
        }

        return lastCode;
    }

    private async Task<string> CreateSecretAsync(string value)
    {
        var name = EmulatorFixture.UniqueName(ResourceNames.SecretPrefix);
        await _secrets.CreateSecretAsync(new CreateSecretRequest { Name = name, SecretString = value });

        return name;
    }
}
