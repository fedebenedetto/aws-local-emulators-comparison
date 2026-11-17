using System.Net;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using EmulatorComparison.Tests.Constants;
using EmulatorComparison.Tests.Infrastructure;

namespace EmulatorComparison.Tests.S3;

[Collection(EmulatorConstants.CollectionName)]
public sealed class S3Tests(EmulatorFixture fixture)
{
    private readonly EmulatorClients _clients = fixture.Clients;
    private readonly IAmazonS3 _s3 = fixture.Clients.S3();

    [Fact]
    public async Task PutBucket_ThenListBuckets_IncludesBucket()
    {
        // Arrange
        var bucket = EmulatorFixture.UniqueName(ResourceNames.BucketPrefix);

        // Act
        await _s3.PutBucketAsync(bucket);
        var buckets = await _s3.ListBucketsAsync();

        // Assert
        Assert.Contains(buckets.Buckets, b => b.BucketName == bucket);
    }

    [Fact]
    public async Task PutObject_ThenGetObject_RoundTripsBodyContentTypeAndMetadata()
    {
        // Arrange
        var bucket = await CreateBucketAsync();
        var put = new PutObjectRequest
        {
            BucketName = bucket,
            Key = "docs/hello.txt",
            ContentBody = "hello world",
            ContentType = "text/plain",
        };
        put.Metadata.Add("owner", "tests");
        await _s3.PutObjectAsync(put);

        // Act
        using var response = await _s3.GetObjectAsync(bucket, "docs/hello.txt");
        using var reader = new StreamReader(response.ResponseStream);
        var body = await reader.ReadToEndAsync();

        // Assert
        Assert.Equal("hello world", body);
        Assert.Equal("text/plain", response.Headers.ContentType);
        Assert.Equal("tests", response.Metadata["x-amz-meta-owner"]);
    }

    [Fact]
    public async Task ListObjectsV2_WithPrefixAndDelimiter_GroupsCommonPrefixes()
    {
        // Arrange
        var bucket = await CreateBucketAsync();
        foreach (var key in new[] { "a/1.txt", "a/2.txt", "a/sub/3.txt", "b/4.txt" })
        {
            await _s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = key, ContentBody = key });
        }

        // Act
        var listed = await _s3.ListObjectsV2Async(new ListObjectsV2Request
        {
            BucketName = bucket,
            Prefix = "a/",
            Delimiter = "/",
        });

        // Assert
        Assert.Equal(
            ["a/1.txt", "a/2.txt"],
            listed.S3Objects
                .Select(o => o.Key)
                .Order()
                .ToArray());
        Assert.Equal(["a/sub/"], listed.CommonPrefixes.ToArray());
    }

    [Fact]
    public async Task DeleteObject_ThenGetObject_ThrowsNoSuchKey()
    {
        // Arrange
        var bucket = await CreateBucketAsync();
        await _s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "gone", ContentBody = "x" });

        // Act
        await _s3.DeleteObjectAsync(bucket, "gone");
        var exception = await Assert.ThrowsAnyAsync<AmazonS3Exception>(() => _s3.GetObjectAsync(bucket, "gone"));

        // Assert
        Assert.Equal(AwsErrorCodes.NoSuchKey, exception.ErrorCode);
        Assert.Equal(HttpStatusCode.NotFound, exception.StatusCode);
    }

    [Fact]
    public async Task PresignedGetUrl_DownloadsObjectWithoutSdk()
    {
        // Arrange
        var bucket = await CreateBucketAsync();
        await _s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = "shared.txt",
            ContentBody = "shared",
        });
        var url = await _s3.GetPreSignedURLAsync(new GetPreSignedUrlRequest
        {
            BucketName = bucket,
            Key = "shared.txt",
            Verb = HttpVerb.GET,
            Expires = DateTime.UtcNow.AddMinutes(5),
            Protocol = ProtocolFor(_clients.Settings.EndpointUrl),
        });
        using var http = _clients.RawHttpClient();

        // Act
        var body = await http.GetStringAsync(url);

        // Assert
        Assert.Equal("shared", body);
    }

    [Fact]
    public async Task PresignedPutUrl_UploadsObjectWithoutSdk()
    {
        // Arrange
        var bucket = await CreateBucketAsync();
        var url = await _s3.GetPreSignedURLAsync(new GetPreSignedUrlRequest
        {
            BucketName = bucket,
            Key = "uploaded.txt",
            Verb = HttpVerb.PUT,
            Expires = DateTime.UtcNow.AddMinutes(5),
            Protocol = ProtocolFor(_clients.Settings.EndpointUrl),
        });
        using var http = _clients.RawHttpClient();

        // Act
        var put = await http.PutAsync(url, new StringContent("via-presigned", Encoding.UTF8));
        using var stored = await _s3.GetObjectAsync(bucket, "uploaded.txt");
        using var reader = new StreamReader(stored.ResponseStream);

        // Assert
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        Assert.Equal("via-presigned", await reader.ReadToEndAsync());
    }

    [Fact]
    public async Task MultipartUpload_TwoParts_ProducesCombinedObject()
    {
        // Arrange
        var bucket = await CreateBucketAsync();
        var initiated = await _s3.InitiateMultipartUploadAsync(bucket, "big.bin");
        var parts = new List<PartETag>();
        for (var partNumber = 1; partNumber <= 2; partNumber++)
        {
            var data = new byte[AwsLimits.S3MinimumPartSize];
            Array.Fill(data, (byte)partNumber);
            var uploaded = await _s3.UploadPartAsync(new UploadPartRequest
            {
                BucketName = bucket,
                Key = "big.bin",
                UploadId = initiated.UploadId,
                PartNumber = partNumber,
                InputStream = new MemoryStream(data),
            });
            parts.Add(new PartETag(partNumber, uploaded.ETag));
        }

        // Act
        var completed = await _s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = bucket,
            Key = "big.bin",
            UploadId = initiated.UploadId,
            PartETags = parts,
        });
        var head = await _s3.GetObjectMetadataAsync(bucket, "big.bin");

        // Assert
        Assert.EndsWith("-2\"", completed.ETag);
        Assert.Equal(2L * AwsLimits.S3MinimumPartSize, head.ContentLength);
    }

    [Fact]
    public async Task CopyObject_DuplicatesContentUnderNewKey()
    {
        // Arrange
        var bucket = await CreateBucketAsync();
        await _s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "source", ContentBody = "copy-me" });

        // Act
        await _s3.CopyObjectAsync(bucket, "source", bucket, "target");
        using var target = await _s3.GetObjectAsync(bucket, "target");
        using var reader = new StreamReader(target.ResponseStream);

        // Assert
        Assert.Equal("copy-me", await reader.ReadToEndAsync());
    }

    [Fact]
    public async Task DeleteBucket_WhenNotEmpty_ThrowsBucketNotEmpty()
    {
        // Arrange
        var bucket = await CreateBucketAsync();
        await _s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = "keep", ContentBody = "x" });

        // Act
        var exception = await Assert.ThrowsAnyAsync<AmazonS3Exception>(() => _s3.DeleteBucketAsync(bucket));

        // Assert
        Assert.Equal(AwsErrorCodes.BucketNotEmpty, exception.ErrorCode);
        Assert.Equal(HttpStatusCode.Conflict, exception.StatusCode);
    }

    private async Task<string> CreateBucketAsync()
    {
        var bucket = EmulatorFixture.UniqueName(ResourceNames.BucketPrefix);
        await _s3.PutBucketAsync(bucket);

        return bucket;
    }

    private static Protocol ProtocolFor(string endpointUrl) =>
        endpointUrl.StartsWith(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            ? Protocol.HTTPS
            : Protocol.HTTP;
}
