using Defra.Cdp.Backend.Api.Mongo;
using Defra.Cdp.Backend.Api.Services.Deployments;
using Defra.Cdp.Backend.Api.Services.Entities;
using Defra.Cdp.Backend.Api.Services.GithubWorkflowEvents.Services;
using Defra.Cdp.Backend.Api.Services.TenantArtifacts;
using Defra.Cdp.Backend.Api.Services.TestSuites;
using Defra.Cdp.Backend.Api.Utils.Clients;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using NSubstitute;

namespace Defra.Cdp.Backend.Api.IntegrationTests.Mongo;

/// <summary>
/// Asks Mongo for its plan, so an index with the wrong fields or order fails here rather than scanning in production.
/// </summary>
public class QueryIndexTests(MongoContainerFixture fixture) : MongoTestSupport(fixture)
{
    [Theory]
    [InlineData("deploymentsV2", "{ status: 'running' }", "{ updated: -1 }", "status_1_updated_-1")]
    [InlineData("deploymentsV2", "{ taskDefinitionArn: 'arn' }", "{ created: -1 }", "taskDefinitionArn_1_created_-1")]
    [InlineData("testruns", "{ testSuite: 'foo' }", "{ created: -1 }", "testSuite_1_created_-1")]
    [InlineData("testruns", "{ }", "{ created: -1 }", "created_-1")]
    [InlineData("appconfigversions", "{ environment: 'dev' }", "{ commitTimestamp: -1 }",
        "environment_1_commitTimestamp_-1")]
    [InlineData("artifacts", "{ repo: 'foo' }", "{ semVer: -1, created: -1 }", "repo_1_semVer_-1_created_-1")]
    [InlineData("artifacts", "{ }", "{ repo: 1, semVer: -1, created: -1 }", "repo_1_semVer_-1_created_-1")]
    public async Task Query_is_sorted_by_its_index(string collection, string filter, string sort, string index)
    {
        var mongo = CreateMongoDbClientFactory();
        CreateIndexes(mongo);

        var plan = await mongo.GetCollection<BsonDocument>(collection).Database.RunCommandAsync<BsonDocument>(
            new BsonDocument
            {
                {
                    "explain", new BsonDocument
                    {
                        { "find", collection },
                        { "filter", BsonDocument.Parse(filter) },
                        { "sort", BsonDocument.Parse(sort) }
                    }
                },
                { "verbosity", "queryPlanner" }
            }, cancellationToken: TestContext.Current.CancellationToken);

        var winningPlan = plan["queryPlanner"]["winningPlan"].ToJson();
        Assert.Contains($"\"indexName\" : \"{index}\"", winningPlan);
        Assert.DoesNotContain("\"stage\" : \"SORT\"", winningPlan);
    }

    // Services create their indexes when constructed
    private static void CreateIndexes(IMongoDbClientFactory mongo)
    {
        var logger = new NullLoggerFactory();
        _ = new DeploymentsService(mongo, Substitute.For<IEntitiesService>(),
            Substitute.For<IUserServiceBackendClient>(), logger);
        _ = new TestRunService(mongo, logger);
        _ = new AppConfigVersionsService(mongo, logger);
        _ = new DeployableArtifactsService(mongo, logger);
    }
}
