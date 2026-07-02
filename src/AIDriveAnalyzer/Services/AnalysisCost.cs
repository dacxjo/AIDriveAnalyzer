namespace AIDriveAnalyzer.Services;

/// <summary>
/// Pure cost math for a single analysed file, in USD. Kept side-effect free so it is trivially
/// unit-testable and so all pricing lives in one place.
/// </summary>
public static class AnalysisCost
{
    /// <summary>Transcription (Whisper) cost: billed per minute of audio.</summary>
    public static decimal Whisper(double audioSeconds, decimal pricePerMinute) =>
        (decimal)(audioSeconds / 60.0) * pricePerMinute;

    /// <summary>Analysis (Claude) cost: billed per input/output token.</summary>
    public static decimal Claude(int inputTokens, int outputTokens, decimal inputPricePerMillion, decimal outputPricePerMillion) =>
        inputTokens / 1_000_000m * inputPricePerMillion +
        outputTokens / 1_000_000m * outputPricePerMillion;

    /// <summary>Total per-file cost (transcription + analysis).</summary>
    public static decimal Total(
        double audioSeconds,
        int inputTokens,
        int outputTokens,
        decimal whisperPricePerMinute,
        decimal claudeInputPricePerMillion,
        decimal claudeOutputPricePerMillion) =>
        Whisper(audioSeconds, whisperPricePerMinute) +
        Claude(inputTokens, outputTokens, claudeInputPricePerMillion, claudeOutputPricePerMillion);
}
