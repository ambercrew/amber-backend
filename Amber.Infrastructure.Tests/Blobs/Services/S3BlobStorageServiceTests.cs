using System.Net;
using System.Security.Cryptography;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amber.Domain.Blobs.ValueObjects;
using Amber.Domain.Users.ValueObjects;
using Amber.Infrastructure.Blobs.Configurations;
using Amber.Infrastructure.Blobs.Services;

namespace Amber.Infrastructure.Tests.Blobs.Services;

/// <summary>
/// Runs against the <c>storage</c> service of <c>docker-compose.local.yml</c>, and is skipped when
/// that isn't running. Every test works with fresh user ids and deletes their objects afterwards.
/// </summary>
[TestClass]
public class S3BlobStorageServiceTests
{
    // Object storage's minimum for every part but the last.
    private const int PartSize = 5 * 1024 * 1024;

    private static readonly ObjectStorageConfiguration Configuration = new()
    {
        ServiceUrl = "http://localhost:8333",
        Region = "hel1",
        BucketName = "amber-blobs",
        AccessKey = "amber-local",
        SecretKey = "amber-local-secret",
    };

    private readonly UserId _userId = UserId.New();
    private readonly UserId _otherUserId = UserId.New();
    private AmazonS3Client _s3 = null!;
    private HttpClient _http = null!;
    private S3BlobStorageService _service = null!;

    private BlobStorageKey Key => BlobStorageKey.For(_userId, BlobId);

    private BlobId BlobId { get; } = BlobId.New();

    [TestInitialize]
    public async Task InitializeAsync()
    {
        _http = new HttpClient();
        // The same settings as the client in Program.cs.
        _s3 = new AmazonS3Client(
            new BasicAWSCredentials(Configuration.AccessKey, Configuration.SecretKey),
            new AmazonS3Config
            {
                ServiceURL = Configuration.ServiceUrl,
                AuthenticationRegion = Configuration.Region,
                ForcePathStyle = true,
                RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
                ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
            }
        );
        _service = new S3BlobStorageService(_s3, Configuration);

        try
        {
            using var response = await _http.GetAsync($"{Configuration.ServiceUrl}/healthz");
        }
        catch (HttpRequestException)
        {
            Assert.Inconclusive(
                "Start it with: docker compose -f docker-compose.local.yml up -d storage"
            );
        }
    }

    [TestCleanup]
    public async Task CleanupAsync()
    {
        if (TestContext.CurrentTestOutcome != UnitTestOutcome.Inconclusive)
        {
            await _service.DeleteAllForUserAsync(_userId);
            await _service.DeleteAllForUserAsync(_otherUserId);
        }

        _s3.Dispose();
        _http.Dispose();
    }

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task CompleteMultipartUploadIfExistsAsync_PartsUploadedThroughUrls_StoresDownloadableObject()
    {
        // Arrange

        var content = RandomNumberGenerator.GetBytes(PartSize + 1000);
        var uploadId = await _service.StartMultipartUploadAsync(Key);
        // Out of order, as a client uploading in parallel would.
        await UploadPartAsync(Key, uploadId, 2, content[PartSize..]);
        await UploadPartAsync(Key, uploadId, 1, content[..PartSize]);
        var parts = await _service.ListUploadedPartsIfExistsAsync(Key, uploadId);

        // Act

        var actual = await _service.CompleteMultipartUploadIfExistsAsync(Key, uploadId, parts!);

        // Assert

        actual.Should().BeTrue();
        parts!.Select(p => (p.PartNumber, p.SizeInBytes)).Should().Equal((1, PartSize), (2, 1000));
        (await _service.GetObjectSizeIfExistsAsync(Key)).Should().Be(content.Length);

        var url = await _service.CreateDownloadUrlAsync(Key, DateTime.UtcNow.AddMinutes(5));
        using var response = await _http.GetAsync(url);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/octet-stream");
        response.Content.Headers.ContentDisposition!.DispositionType.Should().Be("attachment");
        var downloaded = await response.Content.ReadAsByteArrayAsync();
        downloaded.AsSpan().SequenceEqual(content).Should().BeTrue();
    }

    [TestMethod]
    public async Task CompleteMultipartUploadIfExistsAsync_UploadAborted_ReturnsFalse()
    {
        // Arrange

        var uploadId = await _service.StartMultipartUploadAsync(Key);
        await UploadPartAsync(Key, uploadId, 1, [1, 2, 3]);
        var parts = await _service.ListUploadedPartsIfExistsAsync(Key, uploadId);
        await _service.AbortMultipartUploadAsync(Key, uploadId);

        // Act

        var actual = await _service.CompleteMultipartUploadIfExistsAsync(Key, uploadId, parts!);

        // Assert

        actual.Should().BeFalse();
        (await _service.GetObjectSizeIfExistsAsync(Key)).Should().BeNull();
    }

    [TestMethod]
    [DataRow(99)]
    [DataRow(101)]
    [DataRow(100_000)]
    public async Task CreateUploadPartUrlAsync_BodyOfAnotherSize_IsRefusedByStorage(int actualSize)
    {
        // Arrange

        var uploadId = await _service.StartMultipartUploadAsync(Key);
        var url = await _service.CreateUploadPartUrlAsync(
            Key,
            uploadId,
            1,
            100,
            DateTime.UtcNow.AddMinutes(5)
        );

        // Act

        using var body = new ByteArrayContent(new byte[actualSize]);
        using var response = await _http.PutAsync(url, body);

        // Assert

        url.Should().Contain("X-Amz-SignedHeaders=content-length%3Bhost");
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _service.ListUploadedPartsIfExistsAsync(Key, uploadId)).Should().BeEmpty();
    }

    [TestMethod]
    public async Task CreateUploadPartUrlAsync_BodyWithoutDeclaredSize_IsRefusedByStorage()
    {
        // Arrange

        var uploadId = await _service.StartMultipartUploadAsync(Key);
        var url = await _service.CreateUploadPartUrlAsync(
            Key,
            uploadId,
            1,
            100,
            DateTime.UtcNow.AddMinutes(5)
        );
        using var request = new HttpRequestMessage(HttpMethod.Put, url);
        request.Content = new ByteArrayContent(new byte[100_000]);
        // Sent in chunks, so without a Content-Length.
        request.Headers.TransferEncodingChunked = true;

        // Act

        using var response = await _http.SendAsync(request);

        // Assert

        response.IsSuccessStatusCode.Should().BeFalse();
        (await _service.ListUploadedPartsIfExistsAsync(Key, uploadId)).Should().BeEmpty();
    }

    [TestMethod]
    public async Task ListUploadedPartsIfExistsAsync_UploadAborted_ReturnsNull()
    {
        // Arrange

        var uploadId = await _service.StartMultipartUploadAsync(Key);
        await _service.AbortMultipartUploadAsync(Key, uploadId);

        // Act

        var actual = await _service.ListUploadedPartsIfExistsAsync(Key, uploadId);

        // Assert

        actual.Should().BeNull();
    }

    [TestMethod]
    public async Task ListUploadedPartsIfExistsAsync_NothingUploadedYet_ReturnsEmpty()
    {
        // Arrange

        var uploadId = await _service.StartMultipartUploadAsync(Key);

        // Act

        var actual = await _service.ListUploadedPartsIfExistsAsync(Key, uploadId);

        // Assert

        actual.Should().BeEmpty();
    }

    [TestMethod]
    public async Task AbortMultipartUploadAsync_AlreadyAborted_DoesNotThrow()
    {
        // Arrange

        var uploadId = await _service.StartMultipartUploadAsync(Key);
        await _service.AbortMultipartUploadAsync(Key, uploadId);

        // Act

        var act = () => _service.AbortMultipartUploadAsync(Key, uploadId);

        // Assert

        await act.Should().NotThrowAsync();
    }

    [TestMethod]
    public async Task DeleteObjectAsync_ObjectMissing_DoesNotThrow()
    {
        // Act

        var act = () => _service.DeleteObjectAsync(Key);

        // Assert

        await act.Should().NotThrowAsync();
    }

    [TestMethod]
    public async Task DeleteAllForUserAsync_ObjectsAndUploads_DeletesOnlyTheUsers()
    {
        // Arrange

        var a = BlobStorageKey.For(_userId, BlobId.New());
        var b = BlobStorageKey.For(_userId, BlobId.New());
        var otherKey = BlobStorageKey.For(_otherUserId, BlobId.New());
        await PutObjectAsync(a);
        await PutObjectAsync(b);
        await PutObjectAsync(otherKey);
        var pendingKey = BlobStorageKey.For(_userId, BlobId.New());
        var uploadId = await _service.StartMultipartUploadAsync(pendingKey);
        await UploadPartAsync(pendingKey, uploadId, 1, [1, 2, 3]);

        // Act

        await _service.DeleteAllForUserAsync(_userId);

        // Assert

        (await _service.GetObjectSizeIfExistsAsync(a)).Should().BeNull();
        (await _service.GetObjectSizeIfExistsAsync(b)).Should().BeNull();
        (await _service.ListUploadedPartsIfExistsAsync(pendingKey, uploadId)).Should().BeNull();
        (await _service.GetObjectSizeIfExistsAsync(otherKey)).Should().Be(1);
    }

    private async Task UploadPartAsync(
        BlobStorageKey key,
        string uploadId,
        int partNumber,
        byte[] content
    )
    {
        var url = await _service.CreateUploadPartUrlAsync(
            key,
            uploadId,
            partNumber,
            content.Length,
            DateTime.UtcNow.AddMinutes(5)
        );
        using var body = new ByteArrayContent(content);
        using var response = await _http.PutAsync(url, body);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private Task PutObjectAsync(BlobStorageKey key) =>
        _s3.PutObjectAsync(
            new PutObjectRequest
            {
                BucketName = Configuration.BucketName,
                Key = key.Value,
                ContentBody = "x",
            }
        );
}
