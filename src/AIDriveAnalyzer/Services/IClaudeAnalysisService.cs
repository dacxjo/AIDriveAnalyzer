namespace AIDriveAnalyzer.Services;

/// <summary>Markdown produced by Claude plus the token usage reported by the API (for cost tracking).</summary>
public record ClaudeAnalysisResult(string Markdown, int InputTokens, int OutputTokens);

public interface IClaudeAnalysisService
{
    Task<ClaudeAnalysisResult> AnalyzeAudioAsync(string transcription, string fileName, CancellationToken ct = default);
    Task<ClaudeAnalysisResult> AnalyzeVideoAsync(string transcription, IReadOnlyList<VideoFrame> frames, string fileName, CancellationToken ct = default);
}
