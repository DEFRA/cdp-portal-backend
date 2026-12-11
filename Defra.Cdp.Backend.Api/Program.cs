using Defra.Cdp.Backend.Api.Config;
using Defra.Cdp.Backend.Api.Endpoints;
using Defra.Cdp.Backend.Api.Models;
using Defra.Cdp.Backend.Api.Mongo;
using Defra.Cdp.Backend.Api.Scheduler;
using Defra.Cdp.Backend.Api.Services.Audit;
using Defra.Cdp.Backend.Api.Services.AutoDeploymentTriggers;
using Defra.Cdp.Backend.Api.Services.AutoTestRunTriggers;
using Defra.Cdp.Backend.Api.Services.Aws;
using Defra.Cdp.Backend.Api.Services.Aws.Deployments;
using Defra.Cdp.Backend.Api.Services.BucketManagement;
using Defra.Cdp.Backend.Api.Services.Create;
using Defra.Cdp.Backend.Api.Services.Decommissioning;
using Defra.Cdp.Backend.Api.Services.Deployments;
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
using Defra.Cdp.Backend.Api.Services.GithubWorkflowEvents.Services;
using Defra.Cdp.Backend.Api.Services.Grafana;
using Defra.Cdp.Backend.Api.Services.Migrations;
using Defra.Cdp.Backend.Api.Services.MonoLambda;
using Defra.Cdp.Backend.Api.Services.MonoLambda.Handlers;
using Defra.Cdp.Backend.Api.Services.Notifications;
using Defra.Cdp.Backend.Api.Services.Notifications.Slack;
using Defra.Cdp.Backend.Api.Services.Sboms;
using Defra.Cdp.Backend.Api.Services.Scheduler;
using Defra.Cdp.Backend.Api.Services.Scheduler.Model;
using Defra.Cdp.Backend.Api.Services.Scheduler.TestSuiteDeployment;
using Defra.Cdp.Backend.Api.Services.Secrets;
using Defra.Cdp.Backend.Api.Services.Shuttering;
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
using Quartz.Simpl;
using Quartz.Spi;
using Serilog;
using Type = Defra.Cdp.Backend.Api.Services.Entities.Model.Type;

//-------- Configure the WebApplication builder------------------//

Console.WriteLine("Testing that logs work when starting");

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

// Setup the services
builder.Services.Configure<EcsEventListenerOptions>(builder.Configuration.GetSection(EcsEventListenerOptions.Prefix));
builder.Services.Configure<EcrEventListenerOptions>(builder.Configuration.GetSection(EcrEventListenerOptions.Prefix));
builder.Services.Configure<SecretEventListenerOptions>(
    builder.Configuration.GetSection(SecretEventListenerOptions.Prefix));
builder.Services.Configure<MonoLambdaApiOptions>(
    builder.Configuration.GetSection(MonoLambdaApiOptions.Prefix));
builder.Services.Configure<GithubWorkflowEventListenerOptions>(
    builder.Configuration.GetSection(GithubWorkflowEventListenerOptions.Prefix));
builder.Services.Configure<PlatformEventListenerOptions>(
    builder.Configuration.GetSection(PlatformEventListenerOptions.Prefix));
builder.Services.Configure<DeployablesClientOptions>(builder.Configuration.GetSection(DeployablesClientOptions.Prefix));
builder.Services.Configure<CloudWatchMetricsOptions>(builder.Configuration.GetSection(CloudWatchMetricsOptions.Prefix));
builder.Services.Configure<TestRunnerOptions>(builder.Configuration.GetSection(TestRunnerOptions.Prefix));
builder.Services.Configure<SnowOptions>(builder.Configuration.GetSection(SnowOptions.Prefix));

// AWS Clients
builder.Services.AddAwsClients(builder.Configuration, builder.IsDevMode());

// GitHub related services
builder.Services.AddGitHubAuth(builder.Configuration["Github:AuthStrategy"] ?? "app");

builder.Services.AddSingleton<IGithubApiService, GithubApiService>();
builder.Services.AddTransient<PopulateGithubRepositories>();
builder.Services.AddTransient<RepositoryCreationPoller>();
builder.Services.AddTransient<DecommissioningService>();
builder.Services.AddSingleton<IJobFactory, MicrosoftDependencyInjectionJobFactory>();

// Quartz setup for GitHub schedulers
builder.Services.AddHostedService<QuartzSchedulersHostedService>();

// Setting up our services
builder.Services.AddSingleton<IRepositoryService, RepositoryService>();
builder.Services.AddSingleton<IDeployableArtifactsService, DeployableArtifactsService>();
builder.Services.AddSingleton<IDeploymentsService, DeploymentsService>();
builder.Services.AddSingleton<IServiceDeploymentExecutor, ServiceDeploymentExecutor>();
builder.Services.AddSingleton<IEntitiesService, EntitiesService>();
builder.Services.AddSingleton<IEntityTopologyService, EntityTopologyService>();
builder.Services.AddSingleton<IEcrEventsService, EcrEventsService>();
builder.Services.AddSingleton<IEcsEventsService, EcsEventsService>();
builder.Services.AddSingleton<IEnvironmentLookup, EnvironmentLookup>();
builder.Services.AddSingleton<EcrEventListener>();
builder.Services.AddSingleton<EcsEventListener>();
builder.Services.AddSingleton<EcrEventHandler>();
builder.Services.AddSingleton<ITestRunService, TestRunService>();
builder.Services.AddSingleton<ITestRunSnapshotter, TestRunSnapshotter>();
builder.Services.AddSingleton<IAppConfigsService, AppConfigsService>();
builder.Services.AddSingleton<IAppConfigVersionsService, AppConfigVersionsService>();
builder.Services.AddSingleton<ISchedulerService, SchedulerService>();
builder.Services.AddSingleton<ITestSuiteDeployer, TestSuiteDeployer>();
builder.Services.AddSingleton<ICreateResourceWorkflowService, CreateResourceWorkflowService>();
builder.Services.AddSingleton<ITriggerWorkflowService, TriggerWorkflowService>();
builder.Services.AddSingleton<IResourceRequestService, ResourceRequestService>();
builder.Services.AddSingleton<ICreateResourceValidator, CreateResourceValidator>();
builder.Services.AddSingleton<IEntityResourceService, EntityResourceService>();
builder.Services.AddSingleton<ISnowDeploymentTriggerService, SnowDeploymentTriggerService>();
builder.Services.AddSingleton<IBucketManagementService, BucketManagementService>();

// Grafana alert promotion
builder.Services.AddSingleton<IGrafanaPlaygroundService, GrafanaPlaygroundService>();
builder.Services.AddSingleton<IGrafanaPlaygroundsClient, GrafanaPlaygroundsClient>();
builder.Services.AddSingleton<IGrafanaGithubWorkflowService, GrafanaGithubWorkflowService>();
builder.Services.AddSingleton<IGrafanaPromotionRequestService, GrafanaPromotionRequestService>();

// Proxy
builder.Services.AddTransient<ProxyHttpMessageHandler>();

// Deployment Event Handlers
builder.Services.AddSingleton<TaskStateChangeEventHandler>();
builder.Services.AddSingleton<DeploymentStateChangeEventHandler>();
builder.Services.AddSingleton<LambdaMessageHandler>();
builder.Services.AddSingleton<CodeBuildStateChangeHandler>();

// Deployment Trigger Event Handlers
builder.Services.AddSingleton<AutoTestRunTriggerEventHandler>();
builder.Services.AddSingleton<IAutoDeploymentTriggerExecutor, AutoDeploymentTriggerExecutor>();

// Secret Event Handlers
builder.Services.AddSingleton<ISecretsService, SecretsService>();
builder.Services.AddSingleton<IManageSecretsClient, ManageSecretsClient>();
builder.Services.AddSingleton<ISecretEventHandler, SecretEventHandler>();
builder.Services.AddSingleton<SecretEventListener>();

// fetchers
builder.Services.AddSingleton<ISelfServiceOpsClient, SelfServiceOpsClient>();
builder.Services.AddSingleton<IUserServiceBackendClient, UserServiceBackendClient>();

// GitHub Workflow Event Handlers
builder.Services.AddSingleton<GithubWorkflowEventListener>();
builder.Services.AddSingleton<IGithubWorkflowEventHandler, AppConfigsService>();
builder.Services.AddSingleton<IGithubWorkflowEventHandler, AppConfigVersionsService>();
builder.Services.AddSingleton<IGithubWorkflowEventHandler, TeamsEventHandler>();
builder.Services.AddSingleton<IGithubWorkflowEventHandler, UsersEventHandler>();
builder.Services.AddSingleton<IGithubWorkflowEventHandler, ResourceRequestPrEventHandler>();
builder.Services.AddSingleton<IGithubWorkflowEventHandler, ResourceRequestPrClosedHandler>();
builder.Services.AddSingleton<IGithubWorkflowEventHandler, ResourceRequestPrMergedHandler>();
builder.Services.AddSingleton<IGithubWorkflowEventHandler, ResourceRequestFailedHandler>();
builder.Services.AddSingleton<IGithubWorkflowEventHandler, ServiceNowChangeRequestHandler>();

builder.Services.AddSingleton<IShutteringService, ShutteringService>();
builder.Services.AddSingleton<IShutteringArchiveService, ShutteringArchiveService>();

builder.Services.AddSingleton<IAutoDeploymentTriggerService, AutoDeploymentTriggerService>();
builder.Services.AddSingleton<IAutoTestRunTriggerService, AutoTestRunTriggerService>();

builder.Services.AddSingleton<IMongoLock, MongoLock>();
builder.Services.AddSingleton<ITeamsService, TeamsService>();
builder.Services.AddSingleton<IUsersService, UsersService>();

// migrations
builder.Services.AddSingleton<IAvailableMigrations, AvailableMigrations>();
builder.Services.AddSingleton<IDatabaseMigrationService, DatabaseMigrationService>();

// Terminal Auditing
builder.Services.AddSingleton<ITerminalService, TerminalService>();

builder.Services.AddSingleton<IFeatureTogglesService, FeatureTogglesService>();
builder.Services.AddSingleton<IIntegrationOutcomesService, IntegrationOutcomesService>();
builder.Services.AddSingleton<IAuditService, AuditService>();
builder.Services.AddSingleton<ICloudWatchMetricsService, CloudWatchMetricsService>();

// Mono-lambda handlers
builder.Services.Configure<MonoLambdaOptions>(
    builder.Configuration.GetSection(MonoLambdaOptions.Prefix));
builder.Services.AddSingleton<MonoLambdaEventListener>();
builder.Services.AddSingleton<IMonoLambdaTrigger, MonoLambdaTrigger>();
builder.Services.AddSingleton<IMonoLambdaEventHandler, PlatformStateHandler>();
builder.Services.AddSingleton<IMonoLambdaEventHandler, GrafanaSnapshotHandler>();
builder.Services.AddSingleton<IMonoLambdaEventHandler, SecretUpdatesHandler>();
builder.Services.AddSingleton<IEventHistoryFactory, EventHistoryFactory>();

// SBOM deployment pusher
if (builder.IsDevMode())
{
    builder.Services.AddSingleton<ISbomExplorerClient, NoOpSbomExplorerClient>();
}
else
{
    builder.Services.AddSingleton<ISbomExplorerClient, SbomExplorerClient>();
}

builder.Services.AddSingleton<ISbomEcrEventHandler, SbomEcrEventHandler>();
builder.Services.AddSingleton<ISbomDeploymentEventHandler, SbomDeploymentEventHandler>();
builder.Services.AddSingleton<ISbomServiceOwnershipHandler, SbomServiceOwnershipHandler>();

// Notifications
builder.Services.AddSingleton<INotificationDispatcher, NotificationDispatcher>();
builder.Services.AddSingleton<INotificationRuleService, NotificationRuleService>();
builder.Services.AddSingleton<ISlackClient, SlackLambdaClient>();



// Register background SQS listeners
builder.Services.AddHostedService<EcsEventListener>();
builder.Services.AddHostedService<EcrEventListener>();
builder.Services.AddHostedService<SecretEventListener>();
builder.Services.AddHostedService<GithubWorkflowEventListener>();
builder.Services.AddHostedService<MonoLambdaEventListener>();

// Auto-register stats reporters
builder.Services.Scan(scan => scan
    .FromAssemblyOf<IStatsReporter>()
    .AddClasses(classes => classes.AssignableTo<IStatsReporter>())
    .AsImplementedInterfaces()
    .WithSingletonLifetime());

builder.Services.AddSingleton<IUsageStatsService, UsageStatsService>();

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
app.MapSchedulesEndpoint();
app.MapNotificationEndpoints();
app.MapResourcesEndpoint();

app.MapOpenApi();

app.Run();