using Docker.DotNet.Models;
using Testcontainers.MongoDb;
using Testcontainers.Xunit;
using Xunit.Sdk;


namespace Defra.Cdp.Backend.Api.IntegrationTests.Mongo;

public sealed class MongoContainerFixture(IMessageSink messageSink) : ContainerFixture<MongoDbBuilder, MongoDbContainer>(messageSink)
{

    protected override MongoDbBuilder Configure()
    {
        // Each test gets its own database, and Mongo aborts if it runs out of file handles
        return new MongoDbBuilder("mongo:7.0")
            .WithCreateParameterModifier(parameters =>
            {
                parameters.HostConfig ??= new HostConfig();
                parameters.HostConfig.Ulimits = [new Ulimit { Name = "nofile", Soft = 64000, Hard = 64000 }];
            });
    }
    
    [Obsolete("This method is obsolete and will be removed. Use the parameterless Configure() method and create the builder explicitly instead.")]
    protected override MongoDbBuilder Configure(MongoDbBuilder builder)
    {
        return builder
            .WithImage("mongo:7.0");
    }

}