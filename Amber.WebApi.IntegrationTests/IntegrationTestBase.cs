namespace Amber.WebApi.IntegrationTests;

public class IntegrationTestBase
{
    private protected AmberWebApplicationFactory Factory = null!;
    private protected HttpClient HttpClient = null!;

    [TestInitialize]
    public void Initialize() => Start(settings: null);

    /// <summary>Replaces the running app with one using <paramref name="settings" />.</summary>
    private protected void Restart(IReadOnlyDictionary<string, string?> settings)
    {
        Cleanup();
        Start(settings);
    }

    private void Start(IReadOnlyDictionary<string, string?>? settings)
    {
        Factory = new(settings);
        // A real Kestrel server rather than the in-memory test server, so tests go through the
        // same limits and HTTP handling as production (e.g. request body size limits).
        Factory.UseKestrel(0);
        Factory.StartServer();
        HttpClient = Factory.CreateClient();
        // Like the app, which can't sign in without it.
        HttpClient.DefaultRequestHeaders.Add(
            WebApi.Constants.Headers.SupportsRefreshTokens,
            "true"
        );
    }

    [TestCleanup]
    public void Cleanup()
    {
        Factory.Dispose();
        HttpClient.Dispose();
    }
}
