namespace Defra.Cdp.Backend.Api.Services.Usage;

public static class UsageReportExtensions
{
    public static void AddUsageReporting(this IServiceCollection service)
    {
        service.Scan(scan => scan
            .FromAssemblyOf<IStatsReporter>()
            .AddClasses(classes => classes.AssignableTo<IStatsReporter>())
            .AsImplementedInterfaces()
            .WithSingletonLifetime());

        service.AddSingleton<IUsageStatsService, UsageStatsService>();
    }
}