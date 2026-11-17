using Amazon.SQS;
using Amazon.SQS.Model;
using EmulatorComparison.Tests.Constants;
using EmulatorComparison.Tests.Infrastructure;

namespace EmulatorComparison.Tests.Sqs;

[Collection(EmulatorConstants.CollectionName)]
public sealed class SqsTests(EmulatorFixture fixture)
{
    private readonly IAmazonSQS _sqs = fixture.Clients.Sqs();

    [Fact]
    public async Task CreateQueue_ThenGetQueueUrl_ReturnsSameUrl()
    {
        // Arrange
        var name = EmulatorFixture.UniqueName(ResourceNames.QueuePrefix);

        // Act
        var created = await _sqs.CreateQueueAsync(name);
        var found = await _sqs.GetQueueUrlAsync(name);

        // Assert
        Assert.Equal(created.QueueUrl, found.QueueUrl);
    }

    [Fact]
    public async Task SendReceiveDelete_RoundTripsBodyAndAttributes()
    {
        // Arrange
        var queueUrl = await CreateQueueAsync();
        await _sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = queueUrl,
            MessageBody = "hello",
            MessageAttributes = new Dictionary<string, MessageAttributeValue>
            {
                ["kind"] = new() { DataType = "String", StringValue = "greeting" },
            },
        });

        // Act
        var received = await _sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = queueUrl,
            MessageAttributeNames = [QueueAttributeName.All],
            WaitTimeSeconds = 1,
        });
        var message = Assert.Single(received.Messages);
        await _sqs.DeleteMessageAsync(queueUrl, message.ReceiptHandle);
        var afterDelete = await _sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = queueUrl,
            WaitTimeSeconds = 1,
        });

        // Assert
        Assert.Equal("hello", message.Body);
        Assert.Equal("greeting", message.MessageAttributes["kind"].StringValue);
        Assert.Empty(afterDelete.Messages ?? []);
    }

    [Fact]
    public async Task VisibilityTimeout_HidesMessageThenMakesItVisibleAgain()
    {
        // Arrange
        var queueUrl = await CreateQueueAsync();
        await _sqs.SendMessageAsync(queueUrl, "invisible-for-a-while");
        var first = await ReceiveOneAsync(queueUrl, visibilityTimeout: 2);

        // Act
        var whileHidden = await _sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = queueUrl });
        await Task.Delay(TimeSpan.FromSeconds(3));
        var afterTimeout = await ReceiveOneAsync(queueUrl, visibilityTimeout: 30);

        // Assert
        Assert.Empty(whileHidden.Messages ?? []);
        Assert.Equal(first.MessageId, afterTimeout.MessageId);
        Assert.Equal("2", afterTimeout.Attributes[MessageSystemAttributeName.ApproximateReceiveCount]);
    }

    [Fact]
    public async Task ChangeMessageVisibility_ToZero_ReleasesMessageImmediately()
    {
        // Arrange
        var queueUrl = await CreateQueueAsync();
        await _sqs.SendMessageAsync(queueUrl, "release-me");
        var first = await ReceiveOneAsync(queueUrl, visibilityTimeout: 60);

        // Act
        await _sqs.ChangeMessageVisibilityAsync(queueUrl, first.ReceiptHandle, 0);
        var again = await ReceiveOneAsync(queueUrl, visibilityTimeout: 60);

        // Assert
        Assert.Equal(first.MessageId, again.MessageId);
    }

    [Fact]
    public async Task RedrivePolicy_MovesMessageToDeadLetterQueueAfterMaxReceives()
    {
        // Arrange
        var dlqUrl = await CreateQueueAsync();
        var dlqArn = (await _sqs.GetQueueAttributesAsync(dlqUrl, [QueueAttributeName.QueueArn])).QueueARN;
        var sourceUrl = await CreateQueueAsync(new Dictionary<string, string>
        {
            [QueueAttributeName.RedrivePolicy] =
                $"{{\"deadLetterTargetArn\":\"{dlqArn}\",\"maxReceiveCount\":\"1\"}}",
        });
        await _sqs.SendMessageAsync(sourceUrl, "poison");
        await ReceiveOneAsync(sourceUrl, visibilityTimeout: 1);
        await Task.Delay(TimeSpan.FromSeconds(2));

        // Act
        var fromSource = await _sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = sourceUrl,
            WaitTimeSeconds = 1,
        });
        var fromDlq = await _sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = dlqUrl,
            WaitTimeSeconds = 2,
        });

        // Assert
        Assert.Empty(fromSource.Messages ?? []);
        Assert.Equal("poison", Assert.Single(fromDlq.Messages).Body);
    }

    [Fact]
    public async Task FifoQueue_DeduplicatesSameDeduplicationId()
    {
        // Arrange
        var name = EmulatorFixture.UniqueName(ResourceNames.FifoQueuePrefix) + ResourceNames.FifoQueueSuffix;
        var queueUrl = (await _sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = name,
            Attributes = new Dictionary<string, string> { [QueueAttributeName.FifoQueue] = "true" },
        })).QueueUrl;

        // Act
        for (var i = 0; i < 2; i++)
        {
            await _sqs.SendMessageAsync(new SendMessageRequest
            {
                QueueUrl = queueUrl,
                MessageBody = "once",
                MessageGroupId = "group-1",
                MessageDeduplicationId = "dedup-1",
            });
        }

        var received = await _sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = queueUrl,
            MaxNumberOfMessages = AwsLimits.SqsMaxNumberOfMessages,
            WaitTimeSeconds = 1,
        });

        // Assert
        Assert.Single(received.Messages);
    }

    [Fact]
    public async Task SendMessageBatch_DeliversAllEntries()
    {
        // Arrange
        var queueUrl = await CreateQueueAsync();
        var entries = Enumerable.Range(1, 5)
            .Select(i => new SendMessageBatchRequestEntry($"id-{i}", $"body-{i}"))
            .ToList();

        // Act
        var batch = await _sqs.SendMessageBatchAsync(queueUrl, entries);
        var attributes = await _sqs.GetQueueAttributesAsync(
            queueUrl,
            [QueueAttributeName.ApproximateNumberOfMessages]);

        // Assert
        Assert.Equal(5, batch.Successful.Count);
        Assert.Empty(batch.Failed ?? []);
        Assert.Equal(5, attributes.ApproximateNumberOfMessages);
    }

    [Fact]
    public async Task DelaySeconds_HidesMessageUntilDelayElapses()
    {
        // Arrange
        var queueUrl = await CreateQueueAsync();
        await _sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = queueUrl,
            MessageBody = "later",
            DelaySeconds = 2,
        });

        // Act
        var immediately = await _sqs.ReceiveMessageAsync(new ReceiveMessageRequest { QueueUrl = queueUrl });
        var afterDelay = await _sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = queueUrl,
            WaitTimeSeconds = 5,
        });

        // Assert
        Assert.Empty(immediately.Messages ?? []);
        Assert.Equal("later", Assert.Single(afterDelay.Messages).Body);
    }

    [Fact]
    public async Task DeleteQueue_ThenGetQueueUrl_ThrowsQueueDoesNotExist()
    {
        // Arrange
        var name = EmulatorFixture.UniqueName(ResourceNames.QueuePrefix);
        var queueUrl = (await _sqs.CreateQueueAsync(name)).QueueUrl;

        // Act
        await _sqs.DeleteQueueAsync(queueUrl);
        var exception = await Assert.ThrowsAsync<QueueDoesNotExistException>(() => _sqs.GetQueueUrlAsync(name));

        // Assert
        Assert.Equal(AwsErrorCodes.NonExistentQueue, exception.ErrorCode);
    }

    private async Task<string> CreateQueueAsync(Dictionary<string, string>? attributes = null)
    {
        var response = await _sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = EmulatorFixture.UniqueName(ResourceNames.QueuePrefix),
            Attributes = attributes ?? [],
        });

        return response.QueueUrl;
    }

    private async Task<Message> ReceiveOneAsync(string queueUrl, int visibilityTimeout)
    {
        var response = await _sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = queueUrl,
            VisibilityTimeout = visibilityTimeout,
            WaitTimeSeconds = 2,
            MessageSystemAttributeNames = [QueueAttributeName.All],
        });

        return Assert.Single(response.Messages);
    }
}
