namespace AIDriveAnalyzer.Services;

public record AnalysisRunResult(
    int Discovered,
    int Processed,
    int Skipped,
    int Failed,
    decimal CostUsd,
    string? StopReason = null);

public interface IDriveAnalyzerOrchestrator
{
    Task<AnalysisRunResult> RunAsync(CancellationToken ct = default);
}
