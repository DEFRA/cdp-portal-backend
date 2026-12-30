using Defra.Cdp.Backend.Api.IntegrationTests.Mongo;
using Defra.Cdp.Backend.Api.Services.TenantArtifacts;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Defra.Cdp.Backend.Api.IntegrationTests.Services.TenantArtifacts;

public class EcrEventsServiceTest(MongoContainerFixture fixture) : MongoTestSupport(fixture)
{
    [Fact]
    public async Task Saves_the_time_received_as_a_bson_date()
    {
        var ct = TestContext.Current.CancellationToken;
        var mongo = CreateMongoDbClientFactory();
        var service = new EcrEventsService(mongo, new NullLoggerFactory());

        await service.SaveMessage("message-1", "{}", ct);

        var saved = await mongo.GetCollection<BsonDocument>("ecrevents")
            .Find(FilterDefinition<BsonDocument>.Empty).SingleAsync(ct);
        Assert.Equal(BsonType.DateTime, saved["createdAt"].BsonType);
        Assert.Equal(DateTime.UtcNow, saved["createdAt"].ToUniversalTime(), TimeSpan.FromMinutes(1));
    }
}
