using System.Text.Json;

namespace Amber.WebApi.IntegrationTests.Configurations;

[TestClass]
public class SwaggerIntegrationTests : IntegrationTestBase
{
    [TestMethod]
    public async Task GetSwaggerJson_DtoWithEntityId_DescribesIdAsUuidString()
    {
        // Arrange

        const string url = "/swagger/v1/swagger.json";

        // Act

        var json = await HttpClient.GetStringAsync(url);

        // Assert

        using var document = JsonDocument.Parse(json);
        var id = document
            .RootElement.GetProperty("components")
            .GetProperty("schemas")
            .GetProperty("UserInformationDto")
            .GetProperty("properties")
            .GetProperty("id");
        id.GetProperty("type").GetString().Should().Be("string");
        id.GetProperty("format").GetString().Should().Be("uuid");
    }
}
