using System.Text.Json.Serialization;
using Defra.Cdp.Backend.Api.Services.Deployments.Models;
using Defra.Cdp.Backend.Api.Services.Entities.Model;
using Defra.Cdp.Backend.Api.Services.TenantArtifacts.Models;

namespace Defra.Cdp.Backend.Api.Services.Sboms;


public interface ISbomExplorerClient
{
    Task PushRunningServices(string env, List<Deployment> deployments, CancellationToken cancellationToken);
    Task PushLatestVersions(List<ArtifactVersion> versions, CancellationToken cancellationToken);
    Task PushTeams(List<Entity> entities, CancellationToken cancellationToken);
}

/// <summary>
/// A stub version of the client, for use locally when we're not running sbom explorer
/// </summary>
public class NoOpSbomExplorerClient : ISbomExplorerClient
{
    public Task PushRunningServices(string env, List<Deployment> deployments, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task PushLatestVersions(List<ArtifactVersion> versions, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task PushTeams(List<Entity> entities, CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
}


public class SbomExplorerClient : ISbomExplorerClient
{
    private readonly string _baseUrl;
    private readonly HttpClient _client;

    public SbomExplorerClient(IConfiguration configuration, IHttpClientFactory httpClientFactory)
    {
        _baseUrl = configuration.GetValue<string>("SbomExplorerBackendUrl")!;
        if (string.IsNullOrWhiteSpace(_baseUrl))
            throw new ArgumentException("SbomExplorerBackendUrl cannot be null");
        _client = httpClientFactory.CreateClient("ServiceClient");
    }
    
    public async Task PushRunningServices(string env, List<Deployment> deployments, CancellationToken cancellationToken = default)
    {
        var payload = new SbomVersionPayload
        {
            Environment = env, 
            Versions = deployments.Select(d => new SbomVersion { Name = d.Service, Version = d.Version }).ToList()
        };

        var uri = new UriBuilder(_baseUrl) { Path = "/metadata/tags/deployments" }.Uri;
        var result = await _client.PostAsJsonAsync(uri, payload, cancellationToken);
        result.EnsureSuccessStatusCode();
    }
    
    public async Task PushLatestVersions(List<ArtifactVersion> versions, CancellationToken cancellationToken = default)
    {
        var payload = new SbomVersionPayload
        {
            Environment = "latest",
            Versions = versions.Select(d => new SbomVersion { Name = d.Name, Version = d.Version }).ToList()
        };

        var uri = new UriBuilder(_baseUrl) { Path = "/metadata/tags/latest" }.Uri;
        var result = await _client.PostAsJsonAsync(uri, payload, cancellationToken);
        result.EnsureSuccessStatusCode();
    }


    public async Task PushTeams(List<Entity> entities, CancellationToken cancellationToken = default)
    {
        var payload = entities.Select(e => new SbomEntityOwnership
        {
            Name = e.Name, 
            Teams = e.Teams.Where(t => t.TeamId != null).Select(t => t.TeamId).ToList()!
        });

        var uri = new UriBuilder(_baseUrl) { Path = "/metadata/labels/teams" }.Uri;
        var result = await _client.PostAsJsonAsync(uri, payload, cancellationToken);
        result.EnsureSuccessStatusCode();
    }

    record SbomVersion
    {
        [JsonPropertyName("name")]
        public required string Name { get; init; }

        [JsonPropertyName("version")]
        public required string Version { get; init; }
    }
    
    record SbomVersionPayload
    {
        [JsonPropertyName("environment")]
        public required string Environment { get; init; }

        [JsonPropertyName("versions")] 
        public List<SbomVersion> Versions { get; init; } = [];
    }

    record SbomEntityOwnership
    {
        [JsonPropertyName("name")]
        public required string Name { get; init; }

        [JsonPropertyName("teams")] 
        public List<string> Teams { get; init; } = [];
    }
}