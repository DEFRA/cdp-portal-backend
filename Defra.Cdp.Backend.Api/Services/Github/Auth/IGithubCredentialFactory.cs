namespace Defra.Cdp.Backend.Api.Services.Github.Auth;

public interface IGithubCredentialFactory
{
    Task<string?> GetToken(CancellationToken cancellationToken = new());
}