using AIDriveAnalyzer.Configuration;
using AIDriveAnalyzer.Services;
using Microsoft.Extensions.Options;

namespace AIDriveAnalyzer.Tasks;

public class DailyAnalysisTask(
    IAnalysisRunner runner,
    IOptions<AppSettings> options,
    ILogger<DailyAnalysisTask> logger) : BackgroundService
{
    private readonly AnalysisSettings _settings = options.Value.Analysis;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("DailyAnalysisTask started; scheduled daily at {Time} UTC", _settings.DailyRunTime);

        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = GetDelayUntilNextRun();
            logger.LogInformation("Next analysis run in {Delay} (at {RunTime} UTC)", delay, DateTime.UtcNow.Add(delay));

            try
            {
                await Task.Delay(delay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            try
            {
                var result = await runner.RunAsync(stoppingToken);
                if (result is null)
                    logger.LogWarning("Skipped scheduled run; another run was already in progress");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Scheduled analysis run failed");
            }
        }

        logger.LogInformation("DailyAnalysisTask stopping");
    }

    private TimeSpan GetDelayUntilNextRun() => GetDelayUntilNextRun(DateTime.UtcNow, _settings.DailyRunTime);

    internal static TimeSpan GetDelayUntilNextRun(DateTime now, TimeSpan dailyRunTime)
    {
        var nextRun = now.Date.Add(dailyRunTime);
        if (nextRun <= now)
            nextRun = nextRun.AddDays(1);

        return nextRun - now;
    }
}
