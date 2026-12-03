using Defra.Cdp.Backend.Api.Models;
using Defra.Cdp.Backend.Api.Mongo;
using MongoDB.Driver;

namespace Defra.Cdp.Backend.Api.Services.Integrations;

public interface IIntegrationOutcomesService
{
    Task Record(IntegrationOutcome outcome, CancellationToken ct);

    // Failures since the integration's last success in an environment (or since `from` if none), oldest first
    Task<List<IntegrationOutcome>> FailuresSinceLastSuccess(
        string integration,
        string environment,
        DateTime from,
        CancellationToken ct);
}

// Append-only: outcomes are never updated or deleted by code; the TTL index removes them after 7 h, the rule's 6 h
// lookback plus a margin for the TTL job running late
public class IntegrationOutcomesService(IMongoDbClientFactory connectionFactory, ILoggerFactory loggerFactory)
    : MongoService<IntegrationOutcome>(connectionFactory, CollectionName, loggerFactory), IIntegrationOutcomesService
{
    public const string CollectionName = "integrationOutcomes";

    protected override List<CreateIndexModel<IntegrationOutcome>> DefineIndexes(
        IndexKeysDefinitionBuilder<IntegrationOutcome> builder)
    {
        var expireAfterSevenHours = new CreateIndexModel<IntegrationOutcome>(
            builder.Ascending(o => o.At),
            new CreateIndexOptions { ExpireAfter = TimeSpan.FromHours(7) });
        var byIntegration = new CreateIndexModel<IntegrationOutcome>(
            builder.Ascending(o => o.Integration).Ascending(o => o.Environment).Descending(o => o.At));
        return [expireAfterSevenHours, byIntegration];
    }

    public async Task Record(IntegrationOutcome outcome, CancellationToken ct)
    {
        await Collection.InsertOneAsync(outcome, cancellationToken: ct);
    }

    public async Task<List<IntegrationOutcome>> FailuresSinceLastSuccess(
        string integration,
        string environment,
        DateTime from,
        CancellationToken ct)
    {
        var lastSuccess = await Collection
            .Find(o => o.Integration == integration
                       && o.Environment == environment
                       && o.Outcome == IntegrationOutcomeKinds.Success
                       && o.At >= from)
            .SortByDescending(o => o.At)
            .Limit(1)
            .FirstOrDefaultAsync(ct);

        var countFrom = lastSuccess?.At ?? from;

        return await Collection
            .Find(o => o.Integration == integration
                       && o.Environment == environment
                       && o.Outcome == IntegrationOutcomeKinds.Failure
                       && o.At > countFrom)
            .SortBy(o => o.At)
            .ToListAsync(ct);
    }
}
