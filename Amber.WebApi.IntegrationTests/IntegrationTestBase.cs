namespace Amber.WebApi.IntegrationTests;

public class IntegrationTestBase
{
    private protected AmberWebApplicationFactory Factory = null!;
    private protected HttpClient HttpClient = null!;

    [TestInitialize]
    public void Initialize()
    {
        Factory = new();
        // A real Kestrel server rather than the in-memory test server, so tests go through the
        // same limits and HTTP handling as production (e.g. request body size limits).
        Factory.UseKestrel(0);
        Factory.StartServer();
        HttpClient = Factory.CreateClient();
    }

    [TestCleanup]
    public void Cleanup()
    {
        Factory.Dispose();
        HttpClient.Dispose();
    }
}
