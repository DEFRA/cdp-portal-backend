using Defra.Cdp.Backend.Api.Config;

namespace Defra.Cdp.Backend.Api.Services.TestSuites;

public static class TestSuiteExtensions
{
    public static void AddTestSuites(this IServiceCollection service, IConfiguration configuration)
    {
        service.Configure<TestRunnerOptions>(configuration.GetSection(TestRunnerOptions.Prefix));

        service.AddSingleton<ITestRunService, TestRunService>();
        service.AddSingleton<ITestRunSnapshotter, TestRunSnapshotter>();
    }
}
