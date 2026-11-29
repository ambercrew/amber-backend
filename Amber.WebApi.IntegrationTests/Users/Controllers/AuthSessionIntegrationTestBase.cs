using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Amber.Application.Queries.AreCredentialsValid;
using Amber.Application.Users.Commands.SignUpUser;
using Amber.Domain.Users.ValueObjects;
using Amber.Infrastructure.Database;
using Amber.WebApi.Users.Dto;
using Microsoft.Extensions.DependencyInjection;

namespace Amber.WebApi.IntegrationTests.Users.Controllers;

public abstract class AuthSessionIntegrationTestBase : IntegrationTestBase
{
    private protected const string Password = "testPassword123";

    private protected async Task<string> SignUpAsync()
    {
        var username = $"user{Guid.NewGuid():N}"[..20];
        var response = await HttpClient.PostAsJsonAsync(
            "/api/v1/auth/sign-up",
            new SignUpDto(username, Password, $"{username}@test.com", "first", "last")
        );
        response.EnsureSuccessStatusCode();
        return username;
    }

    private protected async Task<SignInResponseDto> SignInAsync(string username) =>
        await ReadAsync(
            await HttpClient.PostAsJsonAsync(
                "/api/v1/auth/sign-in",
                new SignInDto(username, Password)
            )
        );

    private protected Task<HttpResponseMessage> RefreshAsync(string refreshToken) =>
        HttpClient.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshSessionDto(refreshToken));

    private protected async Task<HttpStatusCode> GetUserAsync(string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/user");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (await HttpClient.SendAsync(request)).StatusCode;
    }

    private protected Task<HttpResponseMessage> PostAuthorizedAsync(
        string uri,
        string token,
        object? body = null
    )
    {
        var request = new HttpRequestMessage(HttpMethod.Post, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }
        return HttpClient.SendAsync(request);
    }

    private protected static async Task<SignInResponseDto> ReadAsync(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<SignInResponseDto>())!;
    }

    private protected async Task<HttpStatusCode> SignInStatusAsync(string username, string password)
    {
        var response = await HttpClient.PostAsJsonAsync(
            "/api/v1/auth/sign-in",
            new SignInDto(username, password)
        );
        return response.StatusCode;
    }

    /// <summary>Runs <paramref name="action" /> against the app's database.</summary>
    private protected async Task WithDatabaseAsync(Func<AmberContext, Task> action)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<AmberContext>());
    }

    private protected static UserSessionId SessionIdOf(SignInResponseDto signIn) =>
        new(Guid.ParseExact(signIn.RefreshToken![..signIn.RefreshToken!.IndexOf('.')], "N"));
}
