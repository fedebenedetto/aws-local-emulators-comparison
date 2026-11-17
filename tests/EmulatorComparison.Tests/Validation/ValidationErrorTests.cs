using System.Net;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SecretsManager;
using Amazon.SecretsManager.Model;
using Amazon.SQS;
using Amazon.SQS.Model;
using EmulatorComparison.Tests.Constants;
using EmulatorComparison.Tests.Infrastructure;

namespace EmulatorComparison.Tests.Validation;

[Collection(EmulatorConstants.CollectionName)]
public sealed class ValidationErrorTests(EmulatorFixture fixture)
{
    private const int SmallPartSize = 1024;
    private const string InvalidBucketPrefix = "Invalid_Bucket_";

    private readonly IAmazonSQS _sqs = fixture.Clients.Sqs();
    private readonly IAmazonS3 _s3 = fixture.Clients.S3();
    private readonly IAmazonSecretsManager _secrets = fixture.Clients.SecretsManager();

    [Fact]
    public async Task Sqs_ReceiveMoreThanTenMessages_IsRejected()
    {
        // Arrange
        var queueUrl = (await _sqs.CreateQueueAsync(EmulatorFixture.UniqueName(ResourceNames.QueuePrefix))).QueueUrl;

        // Act
        var exception = await Assert.ThrowsAnyAsync<AmazonSQSException>(() =>
            _sqs.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = queueUrl,
                MaxNumberOfMessages = AwsLimits.SqsMaxNumberOfMessages + 1,
            }));

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, exception.StatusCode);
    }

    [Fact]
    public async Task Sqs_DeleteMessageWithBogusReceiptHandle_ThrowsReceiptHandleIsInvalid()
    {
        // Arrange
        var queueUrl = (await _sqs.CreateQueueAsync(EmulatorFixture.UniqueName(ResourceNames.QueuePrefix))).QueueUrl;

        // Act
        var exception = await Assert.ThrowsAnyAsync<AmazonSQSException>(() =>
            _sqs.DeleteMessageAsync(queueUrl, "not-a-real-receipt-handle"));

        // Assert
        Assert.Equal(AwsErrorCodes.ReceiptHandleIsInvalid, exception.ErrorCode);
    }

    [Fact]
    public async Task S3_PutBucketWithInvalidName_ThrowsInvalidBucketName()
    {
        // Arrange
        var bucket = InvalidBucketPrefix + Guid.NewGuid().ToString("N")[..8];

        // Act
        var exception = await Assert.ThrowsAnyAsync<AmazonS3Exception>(() => _s3.PutBucketAsync(bucket));

        // Assert
        Assert.Equal(AwsErrorCodes.InvalidBucketName, exception.ErrorCode);
    }

    [Fact]
    public async Task S3_GetObjectFromMissingBucket_ThrowsNoSuchBucket()
    {
        // Arrange
        var bucket = EmulatorFixture.UniqueName(ResourceNames.MissingPrefix);

        // Act
        var exception = await Assert.ThrowsAnyAsync<AmazonS3Exception>(() => _s3.GetObjectAsync(bucket, "key"));

        // Assert
        Assert.Equal(AwsErrorCodes.NoSuchBucket, exception.ErrorCode);
    }

    [Fact]
    public async Task S3_CompleteMultipartWithTooSmallFirstPart_ThrowsEntityTooSmall()
    {
        // Arrange
        var bucket = EmulatorFixture.UniqueName(ResourceNames.BucketPrefix);
        await _s3.PutBucketAsync(bucket);
        var initiated = await _s3.InitiateMultipartUploadAsync(bucket, "small-parts.bin");
        var parts = new List<PartETag>();
        foreach (var (partNumber, size) in new[] { (1, SmallPartSize), (2, AwsLimits.S3MinimumPartSize) })
        {
            var uploaded = await _s3.UploadPartAsync(new UploadPartRequest
            {
                BucketName = bucket,
                Key = "small-parts.bin",
                UploadId = initiated.UploadId,
                PartNumber = partNumber,
                InputStream = new MemoryStream(new byte[size]),
            });
            parts.Add(new PartETag(partNumber, uploaded.ETag));
        }

        // Act
        var exception = await Assert.ThrowsAnyAsync<AmazonS3Exception>(() =>
            _s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
            {
                BucketName = bucket,
                Key = "small-parts.bin",
                UploadId = initiated.UploadId,
                PartETags = parts,
            }));

        // Assert
        Assert.Equal(AwsErrorCodes.EntityTooSmall, exception.ErrorCode);
    }

    [Fact]
    public async Task SecretsManager_CreateWithStringAndBinary_IsRejected()
    {
        // Arrange
        var request = new CreateSecretRequest
        {
            Name = EmulatorFixture.UniqueName(ResourceNames.SecretPrefix),
            SecretString = "text",
            SecretBinary = new MemoryStream([1, 2, 3]),
        };

        // Act
        var exception = await Assert.ThrowsAnyAsync<AmazonSecretsManagerException>(() =>
            _secrets.CreateSecretAsync(request));

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, exception.StatusCode);
    }
}
