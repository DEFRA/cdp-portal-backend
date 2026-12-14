namespace Defra.Cdp.Backend.Api.Services.Github.Auth;

public class MockGithubCredentialFactory : IGithubCredentialFactory
{
    public Task<string?> GetToken(CancellationToken cancellationToken = new())
    {
        return Task.FromResult<string?>("local-token");
    }
}