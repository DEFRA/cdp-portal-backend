using Defra.Cdp.Backend.Api.Config;
using Defra.Cdp.Backend.Api.Endpoints;
using Defra.Cdp.Backend.Api.Mongo;
using Defra.Cdp.Backend.Api.Services.Audit;
using Defra.Cdp.Backend.Api.Services.AutoDeploymentTriggers;
using Defra.Cdp.Backend.Api.Services.AutoTestRunTriggers;
using Defra.Cdp.Backend.Api.Services.BucketManagement;
using Defra.Cdp.Backend.Api.Services.CodeBuild;
using Defra.Cdp.Backend.Api.Services.Create;
using Defra.Cdp.Backend.Api.Services.Decommissioning;
using Defra.Cdp.Backend.Api.Services.Deployments;
using Defra.Cdp.Backend.Api.Services.Deployments.Ecs;
using Defra.Cdp.Backend.Api.Services.Entities;
using Defra.Cdp.Backend.Api.Services.Entities.Model;
using Defra.Cdp.Backend.Api.Services.EventHistory;
using Defra.Cdp.Backend.Api.Services.FeatureToggles;
using Defra.Cdp.Backend.Api.Services.Integrations;
using Defra.Cdp.Backend.Api.Services.Github;
using Defra.Cdp.Backend.Api.Services.Github.Auth;
using Defra.Cdp.Backend.Api.Services.Github.ScheduledTasks;
using Defra.Cdp.Backend.Api.Services.Github.Workflows;
using Defra.Cdp.Backend.Api.Services.GithubWorkflowEvents;
using Defra.Cdp.Backend.Api.Services.Grafana;
using Defra.Cdp.Backend.Api.Services.Migrations;
using Defra.Cdp.Backend.Api.Services.MonoLambda;
using Defra.Cdp.Backend.Api.Services.Notifications;
using Defra.Cdp.Backend.Api.Services.Sboms;
using Defra.Cdp.Backend.Api.Services.Scheduler;
using Defra.Cdp.Backend.Api.Services.Scheduler.Model;
using Defra.Cdp.Backend.Api.Services.Secrets;
using Defra.Cdp.Backend.Api.Services.Shuttering;
using Defra.Cdp.Backend.Api.Services.Shuttering.Models;
using Defra.Cdp.Backend.Api.Services.Snow;
using Defra.Cdp.Backend.Api.Services.Teams;
using Defra.Cdp.Backend.Api.Services.TenantArtifacts;
using Defra.Cdp.Backend.Api.Services.Terminal;
using Defra.Cdp.Backend.Api.Services.TestSuites;
using Defra.Cdp.Backend.Api.Services.Usage;
using Defra.Cdp.Backend.Api.Services.Users;
using Defra.Cdp.Backend.Api.Utils;
using Defra.Cdp.Backend.Api.Utils.Auth;
using Defra.Cdp.Backend.Api.Utils.Clients;
using Defra.Cdp.Backend.Api.Utils.Logging;
using Microsoft.AspNetCore.HttpOverrides;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Driver;
using MongoDB.Driver.Authentication.AWS;
using Serilog;
using Type = Defra.Cdp.Backend.Api.Services.Entities.Model.Type;

//-------- Configure the WebApplication builder------------------//

var builder = WebApplication.CreateBuilder(args);

// Grab environment variables
builder.Configuration.AddEnvironmentVariables("CDP");
builder.Configuration.AddEnvironmentVariables();

if (string.IsNullOrWhiteSpace(System.Environment.GetEnvironmentVariable("AWS_REGION")))
{
    throw new InvalidOperationException("AWS_REGION environment variable is not set.");
}

// Serilog
builder.Logging.ClearProviders();
builder.Services.AddHttpContextAccessor();
builder.Host.UseSerilog(CdpLogging.Configuration);

// Load certificates into Trust Store - Note must happen before Mongo and Http client connections.
builder.Services.AddCustomTrustStore();

// Add health checks and http client
builder.Services.AddHealthChecks();

builder.Services.AddHttpClient("DefaultClient", HttpClientConfiguration.Default)
    .AddHeaderPropagation();

builder.Services.AddHttpClient("ServiceClient", HttpClientConfiguration.Default);
builder.Services.AddHttpClient("ManageSecretsClient", HttpClientConfiguration.Default);
builder.Services.AddHttpClient("GrafanaPlaygroundsClient", HttpClientConfiguration.Default);
builder.Services.AddHttpClient("GitHubTokenClient", HttpClientConfiguration.Default);

builder.Services.AddHttpClient("GitHubClient", HttpClientConfiguration.GitHub)
    .ConfigurePrimaryHttpMessageHandler<ProxyHttpMessageHandler>();

builder.Services.AddHttpClient("proxy", HttpClientConfiguration.Proxy)
    .ConfigurePrimaryHttpMessageHandler<ProxyHttpMessageHandler>();

// Propagate trace header.
builder.Services.AddHeaderPropagation(options =>
{
    var traceHeader = builder.Configuration.GetValue<string>("TraceHeader");
    if (!string.IsNullOrWhiteSpace(traceHeader))
    {
        options.Headers.Add(traceHeader);
    }
});

// Handle requests behind Front Door/Load Balancer etc
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders =
        ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

// Setup Bson Serializers ahead of any mongo services (This will cause problems if the enum is used in an index)
BsonSerializer.RegisterSerializer(new EnumSerializer<Type>(BsonType.String));
BsonSerializer.RegisterSerializer(new EnumSerializer<SubType>(BsonType.String));
BsonSerializer.RegisterSerializer(new EnumSerializer<Status>(BsonType.String));
BsonSerializer.RegisterSerializer(new EnumSerializer<ShutteringStatus>(BsonType.String));


if (!BsonClassMap.IsClassMapRegistered(typeof(MongoScheduleTask)))
{
    BsonClassMap.RegisterClassMap<MongoScheduleTask>(cm =>
    {
        cm.AutoMap();
        cm.SetIsRootClass(true);
        cm.AddKnownType(typeof(MongoTestSuiteScheduleTask));
        cm.AddKnownType(typeof(MongoDeployServiceScheduleTask));
    });
}


if (!BsonClassMap.IsClassMapRegistered(typeof(MongoScheduleConfig)))
{
    BsonClassMap.RegisterClassMap<MongoScheduleConfig>(cm =>
    {
        cm.AutoMap();
        cm.SetIsRootClass(true);
        cm.AddKnownType(typeof(MongoOnceConfig));
        cm.AddKnownType(typeof(MongoDailyRecurringConfig));
        cm.AddKnownType(typeof(MongoWeeklyRecurringConfig));
        cm.AddKnownType(typeof(MongoIntervalRecurringConfig));
        cm.AddKnownType(typeof(MongoCronRecurringConfig));
    });
}

// Mongo
MongoClientSettings.Extensions.AddAWSAuthentication();

builder.Services.Configure<MongoConfig>(builder.Configuration.GetSection("Mongo"));
builder.Services.AddSingleton<IMongoDbClientFactory, MongoDbClientFactory>();

// Set-up the services
builder.Services.Configure<MonoLambdaApiOptions>(
    builder.Configuration.GetSection(MonoLambdaApiOptions.Prefix));
builder.Services.Configure<CloudWatchMetricsOptions>(builder.Configuration.GetSection(CloudWatchMetricsOptions.Prefix));
builder.Services.Configure<SnowOptions>(builder.Configuration.GetSection(SnowOptions.Prefix));


// Proxy
builder.Services.AddTransient<ProxyHttpMessageHandler>();

// AWS Clients
builder.Services.AddAwsClients(builder.Configuration, builder.IsDevMode());
builder.Services.AddCreateResources();
builder.Services.AddDeployments(builder.Configuration);
builder.Services.AddGitHubAuth(builder.Configuration["Github:AuthStrategy"] ?? "app");
builder.Services.AddGithubRepos();
builder.Services.AddGithubWorkflowEvents(builder.Configuration);
builder.Services.AddGrafanaAlertPromotion();
builder.Services.AddAppConfigService();
builder.Services.AddMonoLambda(builder.Configuration);
builder.Services.AddSbom(builder.IsDevMode());
builder.Services.AddNotifications();
builder.Services.AddUsageReporting();
builder.Services.AddTenantArtifacts(builder.Configuration);
builder.Services.AddTenantSecrets(builder.Configuration);
builder.Services.AddShuttering();
builder.Services.AddAutoDeploymentTriggers();
builder.Services.AddAutoTestRunTriggers();
builder.Services.AddTestSuites(builder.Configuration);
builder.Services.AddScheduler();

builder.Services.AddTransient<DecommissioningService>();

// Setting up our services
builder.Services.AddSingleton<IEntitiesService, EntitiesService>();
builder.Services.AddSingleton<IEntityTopologyService, EntityTopologyService>();

builder.Services.AddSingleton<IEnvironmentLookup, EnvironmentLookup>();
builder.Services.AddSingleton<ITriggerWorkflowService, TriggerWorkflowService>();

builder.Services.AddSingleton<ISnowDeploymentTriggerService, SnowDeploymentTriggerService>();
builder.Services.AddSingleton<IBucketManagementService, BucketManagementService>();

// Portal Clients
builder.Services.AddSingleton<ISelfServiceOpsClient, SelfServiceOpsClient>();
builder.Services.AddSingleton<IUserServiceBackendClient, UserServiceBackendClient>();

// Helpers and clients
builder.Services.AddSingleton<IMongoLock, MongoLock>();
builder.Services.AddSingleton<ITeamsService, TeamsService>();
builder.Services.AddSingleton<IUsersService, UsersService>();

// migrations
builder.Services.AddSingleton<IAvailableMigrations, AvailableMigrations>();
builder.Services.AddSingleton<IDatabaseMigrationService, DatabaseMigrationService>();

// Terminal Auditing
builder.Services.AddSingleton<ITerminalService, TerminalService>();

builder.Services.AddSingleton<IIntegrationOutcomesService, IntegrationOutcomesService>();

builder.Services.AddSingleton<IFeatureTogglesService, FeatureTogglesService>();
builder.Services.AddSingleton<IAuditService, AuditService>();
builder.Services.AddSingleton<ICloudWatchMetricsService, CloudWatchMetricsService>();

// Persist events in mongo
builder.Services.AddSingleton<IEventHistoryFactory, EventHistoryFactory>();

// Auth
builder.Services.AddCdpAuth(builder.Configuration);
builder.Services.AddAuthorization();

// API docs
builder.Services.AddOpenApi();

//-------- Build and Setup the WebApplication------------------//
var app = builder.Build();

app.UseJsonExceptionHandler();
app.UseRouting();
app.UseAuthorization();
app.UseHeaderPropagation();

// Add endpoints
app.MapRepositoriesEndpoint();
app.MapConfigEndpoint();
app.MapArtifactsAndDeployablesEndpoint();
app.MapDeploymentsEndpoint();
app.MapEntitiesEndpoint();
app.MapTestSuiteEndpoint();
app.MapTenantSecretsEndpoint();
app.MapAdminEndpoint();
app.MapHealthChecks("/health");
app.MapAutoDeploymentTriggerEndpoint();
app.MapAutoTestRunTriggerEndpoint();
app.MapMigrationEndpoints();
app.MapFeatureTogglesEndpoint();
app.MapServiceNowEndpoint();
app.MapShutteringEndpoint();
app.MapTerminalEndpoint();
app.MapDebugEndpoint();
app.MapAuditEndpoint();
app.MapNotificationEndpoints();
app.MapResourcesEndpoint();

app.MapOpenApi();

app.Run();