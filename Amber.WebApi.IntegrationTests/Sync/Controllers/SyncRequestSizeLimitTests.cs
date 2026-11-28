using System.Net;
using System.Net.Http.Headers;
using Amber.WebApi.Sync.Protos;
using Google.Protobuf;

namespace Amber.WebApi.IntegrationTests.Sync.Controllers;

[TestClass]
public class SyncRequestSizeLimitTests : IntegrationTestBase
{
    [TestMethod]
    public async Task Push_BodyAboveGlobalLimitButWithinPushLimit_ReturnsOk()
    {
        // Arrange

        var client = await AuthenticatedHttpClient.CreateAsync(HttpClient, verifyEmail: true);
        await client.SignInAsync();

        var batch = CreateBatchOfSize(Constants.Limits.MaxRequestBodyBytes * 2);

        // Act

        var response = await client.PostAsync(
            "/api/v1/sync/push",
            batch.ToByteArray(),
            bodyType: BodyType.Protobuf
        );

        // Assert

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [TestMethod]
    public async Task Push_BodyAbovePushLimit_ReturnsPayloadTooLarge()
    {
        // Arrange

        var client = await AuthenticatedHttpClient.CreateAsync(HttpClient, verifyEmail: true);
        await client.SignInAsync();

        var body = new byte[Constants.Sync.MaxPushRequestBytes + 1];

        // Act

        // Expect: 100-continue lets Kestrel reject on Content-Length before the body is sent;
        // otherwise it may close the connection mid-upload and the client never sees the 413.
        var response = await client.PostAsync(
            "/api/v1/sync/push",
            body,
            bodyType: BodyType.Protobuf,
            configureRequest: request => request.Headers.ExpectContinue = true
        );

        // Assert

        response.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
    }

    [TestMethod]
    public async Task SignIn_BodyAboveGlobalLimit_ReturnsPayloadTooLarge()
    {
        // Arrange

        var content = new ByteArrayContent(new byte[Constants.Limits.MaxRequestBodyBytes + 1]);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/sign-in")
        {
            Content = content,
        };
        request.Headers.ExpectContinue = true;

        // Act

        var response = await HttpClient.SendAsync(request);

        // Assert

        response.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
    }

    private static ChangeBatch CreateBatchOfSize(long sizeInBytes) =>
        new()
        {
            Cells =
            {
                new CellChange
                {
                    Tbl = "notes",
                    RowId = "row-1",
                    Col = "body",
                    Value = ByteString.CopyFrom(new byte[sizeInBytes]),
                    Hlc = "000000000000001-00000001-device1",
                    DeviceId = "device1",
                },
            },
        };
}
