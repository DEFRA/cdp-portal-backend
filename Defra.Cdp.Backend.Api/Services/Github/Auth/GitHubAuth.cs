namespace Defra.Cdp.Backend.Api.Services.Github.Auth;

public static class GitHubAuth
{
    public static void AddGitHubAuth(this IServiceCollection service, string gitHubAuthStrategy)
    {
        service.AddKeyedSingleton<IGithubCredentialFactory, GithubAppCredentialFactory>("app");
        service.AddSingleton<IGitHubTokenClient, MonoLambdaGitHubTokenClient>();
        service.AddKeyedSingleton<IGithubCredentialFactory, GithubMonoLambdaCredentialFactory>("monolambda");
        service.AddKeyedSingleton<IGithubCredentialFactory, MockGithubCredentialFactory>("mock");
        service.AddSingleton<IGithubCredentialFactory>(sp =>
            sp.GetRequiredKeyedService<IGithubCredentialFactory>(gitHubAuthStrategy));
    }
}