namespace AIDriveAnalyzer.Services;

/// <summary>
/// Singleton gate that guarantees only one analysis run executes at a time,
/// whether triggered by the daily task or the manual endpoint.
/// </summary>
public interface IAnalysisRunner
{
    bool IsRunning { get; }

    /// <summary>Runs an analysis pass and waits for it to finish. Returns null if a run is already in progress.</summary>
    Task<AnalysisRunResult?> RunAsync(CancellationToken ct = default);

    /// <summary>Starts an analysis pass in the background. Returns false if a run is already in progress.</summary>
    bool TryStartBackgroundRun();
}

public class AnalysisRunner(
    IServiceScopeFactory scopeFactory,
    IHostApplicationLifetime lifetime,
    ILogger<AnalysisRunner> logger) : IAnalysisRunner
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public bool IsRunning => _gate.CurrentCount == 0;

    public async Task<AnalysisRunResult?> RunAsync(CancellationToken ct = default)
    {
        if (!await _gate.WaitAsync(0, ct))
        {
            logger.LogWarning("Analysis run requested but one is already in progress");
            return null;
        }

        try
        {
            return await ExecuteRunAsync(ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    public bool TryStartBackgroundRun()
    {
        // Acquire the gate synchronously so the decision to start is atomic — no window where two
        // callers both see "not running" and both believe they started a run.
        if (!_gate.Wait(0))
            return false;

        _ = Task.Run(async () =>
        {
            try
            {
                await ExecuteRunAsync(lifetime.ApplicationStopping);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Background analysis run failed");
            }
            finally
            {
                _gate.Release();
            }
        });

        return true;
    }

    private async Task<AnalysisRunResult> ExecuteRunAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var orchestrator = scope.ServiceProvider.GetRequiredService<IDriveAnalyzerOrchestrator>();
        return await orchestrator.RunAsync(ct);
    }
}
