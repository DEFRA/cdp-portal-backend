using Defra.Cdp.Backend.Api.Services.Github.ScheduledTasks;

namespace Defra.Cdp.Backend.Api.Services.Github;

public static class GithubRepoExtensions
{
    public static void AddGithubRepos(this IServiceCollection service)
    {
        service.AddTransient<PopulateGithubRepositories>();
        service.AddTransient<RepositoryCreationPoller>();
        service.AddSingleton<IGithubApiService, GithubApiService>();
        service.AddSingleton<IRepositoryService, RepositoryService>();
    }
}