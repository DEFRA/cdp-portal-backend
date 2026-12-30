using System.Text.RegularExpressions;
using Defra.Cdp.Backend.Api.Models;
using Defra.Cdp.Backend.Api.Mongo;
using Defra.Cdp.Backend.Api.Services.AutoDeploymentTriggers;
using Defra.Cdp.Backend.Api.Services.Deployments.Models;
using Defra.Cdp.Backend.Api.Services.Entities;
using Defra.Cdp.Backend.Api.Services.Entities.Model;
using Defra.Cdp.Backend.Api.Services.Github.ScheduledTasks;
using Defra.Cdp.Backend.Api.Services.GithubWorkflowEvents.Model;
using Defra.Cdp.Backend.Api.Services.Migrations;
using Defra.Cdp.Backend.Api.Services.Snow.Models;
using Defra.Cdp.Backend.Api.Services.Usage;
using Defra.Cdp.Backend.Api.Utils;
using Defra.Cdp.Backend.Api.Utils.Clients;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Linq;
using static Defra.Cdp.Backend.Api.Services.Deployments.Ecs.DeploymentStatus;
using Type = Defra.Cdp.Backend.Api.Services.Entities.Model.Type;

namespace Defra.Cdp.Backend.Api.Services.Deployments;

public record ServiceStatusChange
{
    public required string DeploymentId { get; init; }
    public required string Environment { get; init; }
    public required string? OldStatus { get; init; }
    public required string NewStatus { get; init; }
    public required string EntityId { get; init; }
    public required string Version { get; init; }
    public string? PreviousVersion { get; init; }
    public string? UserDisplayName { get; init; }
}

public interface IDeploymentsService
{
    Task RegisterDeployment(Deployment deployment, CancellationToken ct);
    Task<bool> LinkDeployment(string cdpId, string lambdaId, CancellationToken ct);
    Task UpdateOverallTaskStatus(Deployment deployment, CancellationToken ct);
    Task<Deployment?> FindDeploymentByLambdaId(string lambdaId, CancellationToken ct);

    Task<ServiceStatusChange?> UpdateDeploymentStatus(string lambdaId, string eventName, string reason,
        CancellationToken ct);

    Task<bool> UpdateServiceNowChangeRequest(ServiceNowChangeRequest changeRequest, CancellationToken ct);

    /// <summary>
    /// Marks the change request as requested again, only if it is still as the caller read it. False when someone else
    /// changed it first, e.g. another click on Retry.
    /// </summary>
    Task<bool> ClaimServiceNowChangeRequestRetry(
        Deployment deployment,
        DateTime requestedAt,
        CancellationToken ct);

    Task UpdateInstance(string cdpDeploymentId, string instanceId, DeploymentInstanceStatus instanceStatus,
        CancellationToken ct);

    Task<Paginated<Deployment>> FindLatest(DeploymentMatchers query,
        int offset = 0,
        int page = 0,
        int size = 0,
        CancellationToken ct = new()
    );


    Task<Paginated<DeploymentOrMigration>> FindLatestWithMigrations(
        DeploymentMatchers query,
        int offset = 0,
        int page = 0,
        int size = 0,
        CancellationToken ct = new()
    );

    Task<Deployment?> FindDeployment(string deploymentId, CancellationToken ct);
    Task<Deployment?> FindDeploymentByTaskArn(string taskArn, CancellationToken ct);

    Task<List<Deployment>> RunningDeploymentsForService(DeploymentMatchers query, CancellationToken ct);
    Task<List<Deployment>> RunningDeploymentsForService(string serviceName, CancellationToken ct);
    Task<DeploymentFilters> GetWhatsRunningWhereFilters(CancellationToken ct);
    Task<DeploymentFilters> GetDeploymentsFilters(CancellationToken ct);
    Task<DeploymentSettings?> FindDeploymentSettings(string service, string environment, CancellationToken ct);
}

public class DeploymentsService(
    IMongoDbClientFactory connectionFactory,
    IEntitiesService entitiesService,
    IUserServiceBackendClient userServiceBackendClient,
    ILoggerFactory loggerFactory)
    : MongoService<Deployment>(connectionFactory, CollectionName, loggerFactory), IDeploymentsService, IStatsReporter
{
    public const string CollectionName = "deploymentsV2";
    public const int DefaultPageSize = 50;
    public const int DefaultPage = 1;
    private const string Migration = "migration";
    private const string Deployment = "deployment";

    private readonly TimeSpan _requestTimeout = TimeSpan.FromMinutes(20);

    private readonly HashSet<string> _excludedDisplayNames =
        new(StringComparer.CurrentCultureIgnoreCase) { "n/a", "admin", "GitHub Workflow" };

    protected override List<CreateIndexModel<Deployment>> DefineIndexes(IndexKeysDefinitionBuilder<Deployment> builder)
    {
        var created = new CreateIndexModel<Deployment>(builder.Descending(d => d.Created));
        var updated = new CreateIndexModel<Deployment>(builder.Descending(d => d.Updated));
        var lambdaId = new CreateIndexModel<Deployment>(builder.Descending(d => d.LambdaId));
        var cdpDeploymentId = new CreateIndexModel<Deployment>(builder.Descending(d => d.CdpDeploymentId));
        var envServiceVersion = new CreateIndexModel<Deployment>(builder.Combine(
            builder.Descending(d => d.Environment),
            builder.Descending(d => d.Service),
            builder.Descending(d => d.Version)
        ));
        var service = new CreateIndexModel<Deployment>(builder.Ascending(d => d.Service));

        var statusUpdated = new CreateIndexModel<Deployment>(
            builder.Ascending(d => d.Status).Descending(d => d.Updated));
        var taskDefinitionArn = new CreateIndexModel<Deployment>(
            builder.Ascending(d => d.TaskDefinitionArn).Descending(d => d.Created));

        return
        [
            created, updated, lambdaId, cdpDeploymentId, envServiceVersion, service, statusUpdated, taskDefinitionArn
        ];
    }

    public async Task RegisterDeployment(Deployment deployment, CancellationToken ct)
    {
        if (deployment.Status == Requested)
        {
            await CleanupRequestedDeployments(deployment.Service, deployment.Environment, ct);

            var runningDeployments = await RunningDeploymentsForService(
                new DeploymentMatchers { ServiceExact = deployment.Service, Environment = deployment.Environment }, ct);
            var previousDeployment = runningDeployments.FirstOrDefault();
            if (previousDeployment != null)
            {
                deployment.PreviousCdpDeploymentId = previousDeployment.CdpDeploymentId;
                deployment.PreviousVersion = previousDeployment.Version;
            }
        }

        await Collection.InsertOneAsync(await WithAuditData(deployment, ct), null, ct);
    }

    /**
     * Updates any previous deployments for this service, in this environment that are still in requested after 20 mins.
     * These records exist because either:
     * - The lambda never actioned the request
     * - The control plane attempted several deployments of the same service at once.
     */
    private async Task CleanupRequestedDeployments(string service, string environment, CancellationToken ct)
    {
        var fb = new FilterDefinitionBuilder<Deployment>();
        var filter = fb.And(
            fb.Eq(d => d.Service, service),
            fb.Eq(d => d.Environment, environment),
            fb.Eq(d => d.Status, Requested),
            fb.Lt(d => d.Created, DateTime.UtcNow.Subtract(_requestTimeout))
        );

        var update = new UpdateDefinitionBuilder<Deployment>()
            .Set(d => d.Status, Failed)
            .Set(d => d.LastDeploymentStatus, SERVICE_DEPLOYMENT_FAILED)
            .Set(d => d.LastDeploymentMessage, "Deployment timed out.");

        var options = new UpdateOptions { IsUpsert = false, };

        var result = await Collection.UpdateManyAsync(filter, update, options, ct);
        if (result.ModifiedCount > 0)
        {
            Logger.LogInformation("Removed {Count} stuck deployments for {Service} in {Environment}",
                result.ModifiedCount, service, environment);
        }
    }

    private async Task<Deployment> WithAuditData(Deployment deployment, CancellationToken ct)
    {
        deployment.Audit = new Models.Audit();
        // Record who owned the service at that point in time
        try
        {
            var entity = await entitiesService.GetEntity(deployment.Service, ct);
            var teams = entity?.Teams ?? [];
            deployment.Audit.ServiceOwners = teams;
        }
        catch (Exception ex)
        {
            Logger.LogError("Failed to lookup teams for {services}, {ex}", deployment.Service, ex);
        }

        // Record which teams the user belonged to at that point in time unless its an auto-deployment
        if (deployment.User?.Id != null &&
            deployment.User.Id != AutoDeploymentConstants.AutoDeploymentId)
        {
            try
            {
                deployment.Audit.User = await userServiceBackendClient.GetUser(deployment.User.Id, ct);
            }
            catch (Exception ex)
            {
                Logger.LogError("Failed to lookup user for {userId}, {ex}", deployment.User?.Id, ex);
            }
        }

        return deployment;
    }

    public async Task<bool> LinkDeployment(string cdpId, string lambdaId, CancellationToken ct)
    {
        // Before we can start recording events, we need to match the CDP Id (which is generated in the portal)
        // to the ID of the lambda that triggered the deployment (lambda Id) which will appear in subsequent ECS messages
        // in the `startedBy` field.
        var update = new UpdateDefinitionBuilder<Deployment>().Set(d => d.LambdaId, lambdaId);
        var result = await Collection.UpdateOneAsync(d => d.CdpDeploymentId == cdpId, update, cancellationToken: ct);
        return result.ModifiedCount == 1;
    }

    public async Task<Deployment?> FindDeploymentByLambdaId(string lambdaId, CancellationToken ct)
    {
        return await Collection
            .WithReadPreference(ReadPreference.Primary)
            .Find(d => d.LambdaId == lambdaId)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<ServiceStatusChange?> UpdateDeploymentStatus(string lambdaId, string eventName, string reason,
        CancellationToken ct)
    {
        var deployment = await FindDeploymentByLambdaId(lambdaId, ct);
        if (deployment == null) return null;

        var oldStatus = deployment.LastDeploymentStatus;

        deployment.LastDeploymentStatus = eventName;
        var update = new UpdateDefinitionBuilder<Deployment>()
            .Set(d => d.LastDeploymentStatus, eventName)
            .Set(d => d.LastDeploymentMessage, reason)
            .Set(d => d.Status, CalculateOverallStatus(deployment));

        await Collection.UpdateOneAsync(d => d.LambdaId == lambdaId, update, cancellationToken: ct);
        return new ServiceStatusChange
        {
            DeploymentId = deployment.CdpDeploymentId,
            Environment = deployment.Environment,
            EntityId = deployment.Service,
            Version = deployment.Version,
            PreviousVersion = deployment.PreviousVersion,
            UserDisplayName = deployment.User?.DisplayName,
            NewStatus = deployment.LastDeploymentStatus,
            OldStatus = oldStatus
        };
    }

    public async Task<bool> UpdateServiceNowChangeRequest(
        ServiceNowChangeRequest changeRequest,
        CancellationToken ct)
    {
        // Field by field, so a workflow event (which has no requestedAt) keeps the time the portal sent the request
        var update = new UpdateDefinitionBuilder<Deployment>()
            .Set(d => d.ServiceNowChangeRequest!.CdpDeploymentId, changeRequest.CdpDeploymentId)
            .Set(d => d.ServiceNowChangeRequest!.Service, changeRequest.Service)
            .Set(d => d.ServiceNowChangeRequest!.Status, changeRequest.Status)
            .Set(d => d.ServiceNowChangeRequest!.WorkflowRunUrl, changeRequest.WorkflowRunUrl)
            .Set(d => d.ServiceNowChangeRequest!.ChangeRequestNumber, changeRequest.ChangeRequestNumber)
            .Set(d => d.ServiceNowChangeRequest!.FailureStage, changeRequest.FailureStage)
            .Set(d => d.ServiceNowChangeRequest!.FailureReason, changeRequest.FailureReason)
            .Set(d => d.ServiceNowChangeRequest!.Attempt, changeRequest.Attempt)
            .Set(d => d.ServiceNowChangeRequest!.MaxAttempts, changeRequest.MaxAttempts);

        if (changeRequest.RequestedAt != null)
        {
            update = update.Set(d => d.ServiceNowChangeRequest!.RequestedAt, changeRequest.RequestedAt);
        }

        var result = await Collection.UpdateOneAsync(
            d => d.CdpDeploymentId == changeRequest.CdpDeploymentId,
            update,
            cancellationToken: ct);

        return result.MatchedCount > 0;
    }

    public async Task<bool> ClaimServiceNowChangeRequestRetry(
        Deployment deployment,
        DateTime requestedAt,
        CancellationToken ct)
    {
        // Compare-and-set: Mongo updates one document atomically, so of two claims on the same state only one matches.
        // Every request sets a new requestedAt, so status and requestedAt are enough to tell whether it changed.
        var fb = Builders<Deployment>.Filter;
        var seen = deployment.ServiceNowChangeRequest;
        var unchanged = seen == null
            ? fb.Eq(d => d.ServiceNowChangeRequest, null)
            : fb.And(
                fb.Eq(d => d.ServiceNowChangeRequest!.Status, seen.Status),
                fb.Eq(d => d.ServiceNowChangeRequest!.RequestedAt, seen.RequestedAt));

        var update = Builders<Deployment>.Update.Set(d => d.ServiceNowChangeRequest, new ServiceNowChangeRequest
        {
            CdpDeploymentId = deployment.CdpDeploymentId,
            Service = deployment.Service,
            Status = ChangeRequestStatuses.Requested,
            RequestedAt = requestedAt
        });

        var result = await Collection.UpdateOneAsync(
            fb.And(fb.Eq(d => d.CdpDeploymentId, deployment.CdpDeploymentId), unchanged),
            update,
            cancellationToken: ct);

        return result.MatchedCount > 0;
    }

    public async Task UpdateInstance(string cdpDeploymentId, string instanceId, DeploymentInstanceStatus instanceStatus,
        CancellationToken ct)
    {
        var fb = Builders<Deployment>.Filter;
        var filter = fb.Eq(d => d.CdpDeploymentId, cdpDeploymentId);

        if (instanceStatus.Version.HasValue)
        {
            // Only apply the write if we haven't stored a version yet, or the incoming version isn't stale.
            // Guards against a redelivered/out-of-order ECS event overwriting a newer status.
            var versionField = new StringFieldDefinition<Deployment, long?>($"instances.{instanceId}.version");
            var versionFilter = fb.Or(
                fb.Exists(versionField, false),
                fb.Lte(versionField, instanceStatus.Version.Value)
            );
            filter = fb.And(filter, versionFilter);
        }

        var update = Builders<Deployment>.Update.Set(d => d.Instances[instanceId], instanceStatus);
        var result = await Collection.UpdateOneAsync(filter, update, cancellationToken: ct);

        if (instanceStatus.Version.HasValue && result.MatchedCount == 0)
        {
            Logger.LogInformation(
                "Skipped stale instance update for {CdpDeploymentId}/{InstanceId}, incoming version {Version}",
                cdpDeploymentId, instanceId, instanceStatus.Version.Value);
        }
    }

    public async Task<Deployment?> FindDeploymentByTaskArn(string taskArn, CancellationToken ct)
    {
        var fb = new FilterDefinitionBuilder<Deployment>();
        var filter = fb.Eq(d => d.TaskDefinitionArn, taskArn);
        var latestFirst = new SortDefinitionBuilder<Deployment>().Descending(d => d.Created);
        return await Collection
            .WithReadPreference(ReadPreference.Primary)
            .Find(filter)
            .Sort(latestFirst)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<List<Deployment>> RunningDeploymentsForService(DeploymentMatchers query, CancellationToken ct)
    {
        var builder = Builders<Deployment>.Filter;
        var filter = builder.In(d => d.Status, [Running, Pending, Undeployed]);

        filter &= query.Filter();

        var pipeline = new EmptyPipelineDefinition<Deployment>()
            .Match(filter)
            .Sort(new SortDefinitionBuilder<Deployment>().Descending(d => d.Updated))
            .Group(d => new { d.Service, d.Environment }, grp => new { Root = grp.FirstN(e => e, 2) })
            .Project(grp => grp.Root);

        var results = await Collection.AggregateAsync(pipeline, cancellationToken: ct);

        /*
         * We pull down the TWO most recently updated deployments and take the most recently created one.
         * The reason for this is there's a mismatch between how ECS sends events for 'stopping' a zero instance
         * services and how we interpret what's running.
         * Going forward it might be useful to surface the two most recent deployments so the running services
         * page can show the switch-over as the deployment rolls out/back.
         */
        return results
            .ToEnumerable(cancellationToken: ct)
            .Where(r => r != null)
            .Select(result => result.OrderByDescending(r => r.Created).FirstOrDefault())
            .ToList()!;
    }

    public async Task<List<Deployment>> RunningDeploymentsForService(string serviceName, CancellationToken ct)
    {
        return await RunningDeploymentsForService(new DeploymentMatchers { ServiceExact = serviceName }, ct);
    }

    public async Task<Paginated<Deployment>> FindLatest(DeploymentMatchers query,
        int offset = 0,
        int page = 0,
        int size = 0,
        CancellationToken ct = new()
    )
    {
        var filter = query.Filter();

        var deployments = await Collection
            .Find(filter)
            .Skip(offset + size * (page - DefaultPage))
            .Limit(size)
            .SortByDescending(d => d.Created)
            .ToListAsync(ct);

        if (query.Favourites?.Length > 0)
        {
            var servicesOwnedByTeam = await entitiesService.GetEntityIds(
                new EntityMatcher
                {
                    Types = [Type.Microservice], Statuses = [Status.Created], TeamIds = query.Favourites
                },
                ct);
            deployments = deployments.OrderByDescending(d => servicesOwnedByTeam.Contains(d.Service)).ToList();
        }

        var totalDeployments = await Collection.CountDocumentsAsync(filter, cancellationToken: ct);

        var totalPages = Math.Max(1, (int)Math.Ceiling((double)totalDeployments / size));

        return new Paginated<Deployment>(deployments, page, size, totalPages);
    }

    public async Task<Paginated<DeploymentOrMigration>> FindLatestWithMigrations(
        DeploymentMatchers query,
        int offset = 0,
        int page = 1,
        int size = 50,
        CancellationToken ct = new()
    )
    {
        var builder = Builders<Deployment>.Filter;
        var builderMigration = Builders<DatabaseMigration>.Filter;
        var filter = query.Filter();
        var migrationFilter = query.FilterMigration();

        switch (query.Kind)
        {
            case Migration:
                filter = builder.Eq(m => m.CdpDeploymentId, null);
                break;
            case Deployment:
                migrationFilter = builderMigration.Eq(m => m.CdpMigrationId, null);
                break;
        }

        var migrationCollection = Collection.Database.GetCollection<DatabaseMigration>("migrations");
        var migrationPipeline = new EmptyPipelineDefinition<DatabaseMigration>()
            .Match(migrationFilter)
            .Project(m => new DeploymentOrMigration { Migration = m, Created = m.Created });

        var pipeline = new EmptyPipelineDefinition<Deployment>()
            .Match(filter)
            .Project(d => new DeploymentOrMigration { Deployment = d, Created = d.Created })
            .UnionWith(migrationCollection, migrationPipeline)
            .Sort(new SortDefinitionBuilder<DeploymentOrMigration>().Descending(d => d.Created))
            .Skip(offset + size * (page - DefaultPage))
            .Limit(size);

        var deployments = await Collection.Aggregate(pipeline, cancellationToken: ct).ToListAsync(ct);

        // TODO favourites should be on the entire result - "bring all favourite things to the front", not just on the current page
        //  we may be able to do this in an easier way in the UI
        if (query.Favourites?.Length > 0)
        {
            var servicesOwnedByTeam = await entitiesService.GetEntityIds(
                new EntityMatcher
                {
                    Types = [Type.Microservice], Statuses = [Status.Created], TeamIds = query.Favourites
                },
                ct);
            deployments = deployments.OrderByDescending(d =>
                servicesOwnedByTeam.Contains((d.Deployment?.Service ?? d.Migration?.Service)!)
            ).ToList();
        }

        var totalDeployments = await Collection.CountDocumentsAsync(filter, cancellationToken: ct);

        var totalPages = Math.Max(1, (int)Math.Ceiling((double)totalDeployments / size));

        return new Paginated<DeploymentOrMigration>(deployments, page, size, totalPages);
    }

    public async Task<Deployment?> FindDeployment(string deploymentId, CancellationToken ct)
    {
        return await Collection
            .WithReadPreference(ReadPreference.Primary)
            .Find(d => d.CdpDeploymentId == deploymentId)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<DeploymentSettings?> FindDeploymentSettings(string service, string environment,
        CancellationToken ct)
    {
        var fb = new FilterDefinitionBuilder<Deployment>();
        var filter = fb.And(fb.Eq(d => d.Service, service), fb.Eq(d => d.Environment, environment));
        var sort = new SortDefinitionBuilder<Deployment>().Descending(d => d.Created);

        return await Collection
            .Find(filter)
            .Sort(sort)
            .Project(d => new DeploymentSettings { Cpu = d.Cpu, Memory = d.Memory, InstanceCount = d.InstanceCount })
            .FirstOrDefaultAsync(ct);
    }

    public async Task UpdateOverallTaskStatus(Deployment deployment, CancellationToken ct)
    {
        var update = Builders<Deployment>.Update
            .Set(d => d.Status, deployment.Status)
            .Set(d => d.Unstable, deployment.Unstable)
            .Set(d => d.Updated, deployment.Updated)
            .Set(d => d.TaskDefinitionArn, deployment.TaskDefinitionArn)
            .Set(d => d.FailureReasons, deployment.FailureReasons);

        await Collection.FindOneAndUpdateAsync(d => d.Id == deployment.Id, update, cancellationToken: ct);
    }

    private async Task<List<UserDetails>> UserDetailsList(CancellationToken ct)
    {
        var userFilter = Builders<Deployment>.Filter.And(
            Builders<Deployment>.Filter.Ne(d => d.User, null),
            Builders<Deployment>.Filter.Nin(d => d.User!.DisplayName, _excludedDisplayNames)
        );

        var users = await Collection
            .Distinct<Deployment, UserDetails>(d => d.User!, userFilter, cancellationToken: ct)
            .ToListAsync(ct);

        users.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));

        return users;
    }

    public async Task<DeploymentFilters> GetDeploymentsFilters(CancellationToken ct)
    {
        var serviceNames = await Collection
            .Distinct(d => d.Service, FilterDefinition<Deployment>.Empty, cancellationToken: ct)
            .ToListAsync(ct);

        var deploymentStatusesTask = Collection
            .Distinct(d => d.Status, FilterDefinition<Deployment>.Empty, cancellationToken: ct)
            .ToListAsync(ct);

        var migrationStatusesTask = Collection.Database
            .GetCollection<DatabaseMigration>("migrations")
            .Distinct(m => m.Status, FilterDefinition<DatabaseMigration>.Empty, cancellationToken: ct)
            .ToListAsync(ct);

        await Task.WhenAll(deploymentStatusesTask, migrationStatusesTask);

        var allStatuses = new HashSet<string>(
            deploymentStatusesTask.Result
                .Concat(migrationStatusesTask.Result)
                .Where(s => !string.IsNullOrWhiteSpace(s)),
            StringComparer.OrdinalIgnoreCase
        );

        var statuses = allStatuses.OrderBy(s => s).ToList();

        var users = await UserDetailsList(ct);

        var kinds = new List<string> { Deployment, Migration };

        serviceNames.Sort();

        return new DeploymentFilters { Services = serviceNames, Users = users, Statuses = statuses, Kinds = kinds };
    }

    public async Task<DeploymentFilters> GetWhatsRunningWhereFilters(CancellationToken ct)
    {
        var builder = Builders<Deployment>.Filter;
        var filter = builder.In(d => d.Status, [Running, Pending, Undeployed]);

        var serviceNames = await Collection
            .Distinct(d => d.Service, filter, cancellationToken: ct)
            .ToListAsync(ct);

        List<string> statuses = [Running, Pending, Undeployed];

        var users = await UserDetailsList(ct);

        serviceNames.Sort();
        statuses.Sort();

        return new DeploymentFilters { Services = serviceNames, Users = users, Statuses = statuses };
    }

    public async Task ReportStats(ICloudWatchMetricsService metrics, CancellationToken cancellationToken)
    {
        var totalDeployments =
            await Collection.CountDocumentsAsync(FilterDefinition<Deployment>.Empty, null, cancellationToken);
        metrics.RecordCount("DeploymentsTotal", null, totalDeployments);

        var totalDeploymentsExcludingAutoDeploy =
            await Collection.CountDocumentsAsync(d => d.User!.Id != AutoDeploymentConstants.AutoDeploymentId, null,
                cancellationToken);
        metrics.RecordCount("DeploymentsTotalExcludingAuto", null, totalDeploymentsExcludingAutoDeploy);

        var pipeline = new EmptyPipelineDefinition<Deployment>()
            .Group(x => x.Environment, g => new { Environment = g.Key, Count = g.Count() });

        var totalByEnvironment =
            await Collection.Aggregate(pipeline, null, cancellationToken).ToListAsync(cancellationToken);
        foreach (var deployment in totalByEnvironment)
        {
            metrics.RecordCount("DeploymentsTotalByEnvironment",
                new Dictionary<string, string> { { "Environment", deployment.Environment } }, deployment.Count);
        }
    }
}

public record DeploymentMatchers(
    string? Service = null,
    string? ServiceExact = null,
    string? Environment = null,
    string[]? Environments = null,
    string? Status = null,
    string[]? Services = null,
    string? User = null,
    string[]? Favourites = null, // Handled outside of mongo
    string? Kind = null, // handled outside of mongo
    string? From = null,
    string? To = null
)
{
    /// <summary>
    /// False when From or To is set but isn't a date, in which case Filter() throws.
    /// </summary>
    public bool HasValidDates() => IsBlankOrDate(From) && IsBlankOrDate(To);

    private static bool IsBlankOrDate(string? value) =>
        string.IsNullOrWhiteSpace(value) || DateTime.TryParse(value, out _);

    public FilterDefinition<Deployment> Filter()
    {
        var builder = Builders<Deployment>.Filter;
        var filter = builder.Empty;

        if (!string.IsNullOrWhiteSpace(ServiceExact))
        {
            filter &= builder.Eq(d => d.Service, ServiceExact);
        }

        if (!string.IsNullOrWhiteSpace(Service))
        {
            filter &= builder.Regex(d => d.Service, new BsonRegularExpression(Regex.Escape(Service), "i"));
        }

        if (!string.IsNullOrWhiteSpace(Environment))
        {
            filter &= builder.Eq(d => d.Environment, Environment);
        }

        if (Environments is { Length: > 0 })
        {
            filter &= builder.In(d => d.Environment, Environments);
        }

        if (!string.IsNullOrWhiteSpace(Status))
        {
            filter &= builder.Eq(d => d.Status, Status.ToLower());
        }

        if (!string.IsNullOrWhiteSpace(User))
        {
            filter &= builder.Or(
                builder.Eq(d => d.User!.Id, User),
                builder.Eq(d => d.User!.DisplayName, User));
        }

        if (Services is { Length: > 0 })
        {
            filter &= builder.In(d => d.Service, Services);
        }

        if (From != null || To != null)
        {
            var from = string.IsNullOrWhiteSpace(From) ? DateTime.MinValue : DateTime.Parse(From);
            var to = string.IsNullOrWhiteSpace(To) ? DateTime.MaxValue : DateTime.Parse(To);

            var overlapFilter =
                builder.Lte(d => d.Created, to) &
                builder.Or(
                    builder.Eq(d => d.Status, "running"),
                    builder.And(
                        builder.Eq(d => d.Status, "stopped"),
                        builder.Gte(d => d.Updated, from)
                    )
                );

            filter &= overlapFilter;
        }

        return filter;
    }

    public FilterDefinition<DatabaseMigration> FilterMigration()
    {
        var builder = Builders<DatabaseMigration>.Filter;
        var filter = builder.Empty;

        if (!string.IsNullOrWhiteSpace(Service))
        {
            filter &= builder.Regex(d => d.Service, new BsonRegularExpression(Regex.Escape(Service), "i"));
        }

        if (!string.IsNullOrWhiteSpace(Environment))
        {
            filter &= builder.Eq(d => d.Environment, Environment);
        }

        if (Environments is { Length: > 0 })
        {
            filter &= builder.In(d => d.Environment, Environments);
        }

        if (!string.IsNullOrWhiteSpace(Status))
        {
            filter &= builder.Eq(d => d.Status, Status.ToLower());
        }

        if (!string.IsNullOrWhiteSpace(User))
        {
            filter &= builder.Or(
                builder.Eq(d => d.User.Id, User),
                builder.Eq(d => d.User.DisplayName, User));
        }

        if (Services is { Length: > 0 })
        {
            filter &= builder.In(d => d.Service, Services);
        }

        return filter;
    }
}