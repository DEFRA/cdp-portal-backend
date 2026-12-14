using System.Net;
using Defra.Cdp.Backend.Api.Services.Github.Auth;
using Defra.Cdp.Backend.Api.Services.MonoLambda;
using NSubstitute;

namespace Defra.Cdp.Backend.Api.Tests.Services.Github.Auth;

public class GithubMonoLambdaCredentialFactoryTest
{
    [Fact]
    public async Task Test_new_token_is_requested()
    {
        var mockTokenClient = Substitute.For<IGitHubTokenClient>();
        mockTokenClient.GetToken(Arg.Any<CancellationToken>()).Returns(_ => new ApiResult<MonoLambdaGitHubToken>(true,
            HttpStatusCode.OK, null, new MonoLambdaGitHubToken
            {
                ExpiresAt = DateTime.UtcNow.AddHours(2),
                Token = "123456"
            }));

        var creds = new GithubMonoLambdaCredentialFactory(mockTokenClient);
        var token = await creds.GetToken(TestContext.Current.CancellationToken);
        Assert.Equal("123456", token);
    }

    [Fact]
    public async Task Test_cached_token_is_used()
    {
        var mockTokenClient = Substitute.For<IGitHubTokenClient>();
        mockTokenClient.GetToken(Arg.Any<CancellationToken>()).Returns(_ => new ApiResult<MonoLambdaGitHubToken>(true,
            HttpStatusCode.OK, null, new MonoLambdaGitHubToken
            {
                ExpiresAt = DateTime.UtcNow.AddHours(2),
                Token = Random.Shared.GetHexString(32)
            }));

        var creds = new GithubMonoLambdaCredentialFactory(mockTokenClient);

        await creds.GetToken(TestContext.Current.CancellationToken);
        await creds.GetToken(TestContext.Current.CancellationToken);

        await mockTokenClient.Received(1).GetToken(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Test_cached_not_used_when_less_than_thirty_secs_remains()
    {
        var mockTokenClient = Substitute.For<IGitHubTokenClient>();

        mockTokenClient.GetToken(Arg.Any<CancellationToken>()).Returns(_ => new ApiResult<MonoLambdaGitHubToken>(true,
            HttpStatusCode.OK, null, new MonoLambdaGitHubToken
            {
                ExpiresAt = DateTime.UtcNow.AddSeconds(25),
                Token = Random.Shared.GetHexString(32)
            }));

        var creds = new GithubMonoLambdaCredentialFactory(mockTokenClient);

        var token1 = await creds.GetToken(TestContext.Current.CancellationToken);
        var token2 = await creds.GetToken(TestContext.Current.CancellationToken);

        Assert.NotEqual(token2, token1);
        await mockTokenClient.Received(2).GetToken(Arg.Any<CancellationToken>());
    }
}