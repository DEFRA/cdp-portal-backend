using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Defra.Cdp.Backend.Api.Config;
using Defra.Cdp.Backend.Api.Services.MonoLambda;
using Defra.Cdp.Backend.Api.Utils;
using Microsoft.Extensions.Options;
using Environment = System.Environment;

namespace Defra.Cdp.Backend.Api.Services.Github.Auth;

public class GithubMonoLambdaCredentialFactory(
    IGitHubTokenClient tokenClient)
    : IGithubCredentialFactory
{
    private DateTime _expiresAt;
    private string? _cachedToken;

    public async Task<string?> GetToken(CancellationToken cancellationToken = new())
    {
        
        if (_cachedToken != null && _expiresAt.Subtract(TimeSpan.FromSeconds(30))> DateTimeOffset.Now)
        {
            return _cachedToken;
        }

        var tokenResult = await tokenClient.GetToken(cancellationToken);
        if (tokenResult is { IsSuccess: true, Response: not null })
        {
            _expiresAt = tokenResult.Response.ExpiresAt;
            _cachedToken = tokenResult.Response.Token;
            return _cachedToken;
        }

        throw new Exception(tokenResult.ErrorMessage);
    }
}

public interface IGitHubTokenClient
{
    Task<ApiResult<MonoLambdaGitHubToken>> GetToken(CancellationToken cancellationToken);
}

public record MonoLambdaGitHubTokenBody
{
    [JsonPropertyName("body")] public required MonoLambdaGitHubToken Body { get; init; }
}

public record MonoLambdaGitHubToken
{
    [JsonPropertyName("token")] public required string Token { get; init; }

    [JsonPropertyName("expires_at")] public required DateTime ExpiresAt { get; init; }

    [JsonPropertyName("repositories")] public List<string> Repositories { get; init; } = [];

    [JsonPropertyName("permissions")] public Dictionary<string, string> Permissions { get; init; } = [];
}

public record MonoLambdaGitHubTokenRequest
{
    [JsonPropertyName("repositories")] public List<string> Repositories { get; init; } = [];
}

public class MonoLambdaGitHubTokenClient(
    IOptions<MonoLambdaApiOptions> options,
    IHttpClientFactory httpClientFactory,
    ILogger<MonoLambdaGitHubTokenClient> logger
) : MonoLambdaApiClient(options, httpClientFactory.CreateClient("GitHubTokenClient")), IGitHubTokenClient
{
    public async Task<ApiResult<MonoLambdaGitHubToken>> GetToken(CancellationToken cancellationToken)
    {
        var cdpEnvironment = Environment.GetEnvironmentVariable("ENVIRONMENT") ?? CdpEnvironments.Management;
        var path = "/github/token";

        var (isSuccess, statusCode, responseBody) = await SendAsync(
            HttpMethod.Post,
            cdpEnvironment,
            path,
            new MonoLambdaGitHubTokenRequest(),
            cancellationToken
        );
        if (!isSuccess)
        {
            logger.LogWarning(
                "Get-github-token API returned {StatusCode}",
                (int)statusCode
            );
            return ApiResult<MonoLambdaGitHubToken>.Failure(
                statusCode,
                ExtractErrorMessage(responseBody) ?? "Get-github-token request failed"
            );
        }
        logger.LogInformation("git github token response code {StatusCode}", statusCode);
        var resources = ParseResponseBody(responseBody, logger);
        if (resources == null)
        {
            logger.LogWarning("Get-github-token API returned malformed success body");
            return ApiResult<MonoLambdaGitHubToken>.Failure(HttpStatusCode.BadGateway,
                "Get-github-token response was invalid");
        }

        return ApiResult<MonoLambdaGitHubToken>.Success(resources);
    }

    private static MonoLambdaGitHubToken? ParseResponseBody(string responseBody, ILogger<MonoLambdaGitHubTokenClient> logger)
    {
        if (string.IsNullOrWhiteSpace(responseBody))
        {
            return null;
        }

        try
        {
            var token = JsonSerializer.Deserialize<MonoLambdaGitHubTokenBody>(responseBody);
            return token?.Body;
        }
        catch (JsonException exception)
        {
            logger.LogError(exception, "failed to parse get-github-token response body");
            if (!responseBody.Contains("token"))
            {
                // temp: remove before merge
                logger.LogError("failed get-github-token body: {Body}", responseBody);
            }
            else
            {
                logger.LogError("failed get-github-token body, contains token {Redacted}", Regex.Replace(responseBody, "ghs.+\"", "REDACTED"));
            }
            return null;
        }
    }
}