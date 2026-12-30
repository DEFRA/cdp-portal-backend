using Defra.Cdp.Backend.Api.Scheduler;
using Defra.Cdp.Backend.Api.Services.Scheduler.TestSuiteDeployment;
using Quartz.Simpl;
using Quartz.Spi;

namespace Defra.Cdp.Backend.Api.Services.Scheduler;

public static class SchedulerExtensions
{
    public static void AddScheduler(this IServiceCollection service)
    {
        service.AddSingleton<ISchedulerService, SchedulerService>();
        service.AddSingleton<ITestSuiteDeployer, TestSuiteDeployer>();
        service.AddSingleton<IJobFactory, MicrosoftDependencyInjectionJobFactory>();

        // Start the Quartz schedulers
        service.AddHostedService<QuartzSchedulersHostedService>();
    }
}
