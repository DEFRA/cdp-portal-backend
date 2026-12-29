using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using Defra.Cdp.Backend.Api.Services.Create;
using Defra.Cdp.Backend.Api.Services.Entities;
using Defra.Cdp.Backend.Api.Services.Github.ScheduledTasks;
using Defra.Cdp.Backend.Api.Services.MonoLambda.Models;
using Defra.Cdp.Backend.Api.Services.Sboms;
using Defra.Cdp.Backend.Api.Utils;
using Defra.Cdp.Backend.Api.Utils.Clients;
using JsonException = System.Text.Json.JsonException;

namespace Defra.Cdp.Backend.Api.Services.MonoLambda.Handlers;

internal class Header
{
    [property: JsonPropertyName("payload_version")]
    public string? PayloadVersion { get; init; }
    [property: JsonPropertyName("compression")]
    public string? Compression { get; init; }
}

public class PlatformStateHandler(IEntitiesService entitiesService, IResourceRequestService resourceRequestService, IUserServiceBackendClient userServiceBackendClient, ISbomServiceOwnershipHandler serviceOwnershipHandler, ILoggerFactory loggerFactory) : IMonoLambdaEventHandler
{
    public string EventType => "platform_state";
    public bool PersistEvents => true;

    private readonly ILogger<PlatformStateHandler> _logger = loggerFactory.CreateLogger<PlatformStateHandler>();

    public async Task HandleAsync(JsonElement message, CancellationToken cancellationToken)
    {
        var header = message.Deserialize<Header>();
        if (header == null)
        {
            throw new Exception("Failed to parse platform state headers");
        }

        // Compare received version vs supported version.
        if (header.PayloadVersion != TenantDataVersion.Version)
        {
            // Mismatch doesn't always mean it won't work, but its worth warning.
            _logger.LogWarning("Platform State payload version mismatch got: {ReceivedVersion} wanted {CurrentVersion}. Consider regenerating the C# classes.", header.PayloadVersion, TenantDataVersion.Version);
        }

        if (!message.TryGetProperty("payload", out var payload))
        {
            throw new Exception("Platform state payload is missing a payload or was not a string");
        }

        // Check if payload is compressed
        var state = header.Compression switch
        {
            null => payload.Deserialize<PlatformStatePayload>(),
            "gzip" => await DecompressAndDeserialize<PlatformStatePayload>(payload.GetString() ?? ""),
            _ => throw new Exception($"Unsupported compression {header.Compression}")
        };

        if (state == null)
        {
            throw new Exception("Platform State payload was null!");
        }

        _logger.LogInformation("Payload model version {Version}", header.PayloadVersion);
        _logger.LogInformation("tf-svc-infra serial {Serial}", state.TerraformSerials.Tfsvcinfra);
        _logger.LogInformation("Grafana serial {Serial}", state.TerraformSerials.Tfgrafana);
        _logger.LogInformation("Opensearch serial {Serial}", state.TerraformSerials.Tfopensearch);
        _logger.LogInformation("VanityUrls serial {Serial}", state.TerraformSerials.Tfvanityurl);
        _logger.LogInformation("WAF serial {Serial}", state.TerraformSerials.Tfwaf);

        var cdpTeams = await userServiceBackendClient.GetLatestCdpTeamsInformation(cancellationToken);
        var userServiceTeams = (cdpTeams ?? []).ToDictionary(team => team.teamId!, team => team);
        await entitiesService.UpdateEnvironmentState(state, userServiceTeams, cancellationToken);
        await entitiesService.BulkUpdateEntityStatus(cancellationToken);
        
        // Entities always exist in management (mainly for ECR/build permissions) & ownership info is the same across
        // all environments.
        if (state.Environment == CdpEnvironments.Management)
        {
            await serviceOwnershipHandler.Handle(cancellationToken);
        }
        
        // Update any open resource requests
        await resourceRequestService.UpdateCompleted(cancellationToken);
    }

    public static async Task<T> DecompressAndDeserialize<T>(string base64CompressedData)
    {
        if (string.IsNullOrEmpty(base64CompressedData))
        {
            throw new ArgumentException("Base64 compressed data cannot be null or empty.", nameof(base64CompressedData));
        }

        var compressedBytes = Convert.FromBase64String(base64CompressedData);

        using var compressedStream = new MemoryStream(compressedBytes);
        await using var decompressedStream = new GZipStream(compressedStream, CompressionMode.Decompress);

        var result = await JsonSerializer.DeserializeAsync<T>(decompressedStream);
        return result ?? throw new JsonException("Deserialization resulted in a null object, check the JSON structure.");
    }
}