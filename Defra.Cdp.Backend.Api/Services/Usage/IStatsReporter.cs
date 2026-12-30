using Defra.Cdp.Backend.Api.Utils;

namespace Defra.Cdp.Backend.Api.Services.Usage;

public interface IStatsReporter
{
    Task ReportStats(ICloudWatchMetricsService metrics, CancellationToken cancellationToken);
}