using AIDriveAnalyzer.Services;

namespace AIDriveAnalyzer.Tests;

public class AnalysisCostTests
{
    [Fact]
    public void Whisper_IsBilledPerMinute()
    {
        // 90s = 1.5 min * $0.006/min = $0.009
        Assert.Equal(0.009m, AnalysisCost.Whisper(90, 0.006m));
    }

    [Fact]
    public void Whisper_IsZero_ForNoAudio()
    {
        Assert.Equal(0m, AnalysisCost.Whisper(0, 0.006m));
    }

    [Fact]
    public void Claude_SumsInputAndOutput()
    {
        // 0.5M in * $3 + 0.2M out * $15 = 1.5 + 3.0 = 4.5
        Assert.Equal(4.5m, AnalysisCost.Claude(500_000, 200_000, 3m, 15m));
    }

    [Fact]
    public void Total_CombinesTranscriptionAndAnalysis()
    {
        // 0.009 (whisper) + 4.5 (claude) = 4.509
        var total = AnalysisCost.Total(
            audioSeconds: 90,
            inputTokens: 500_000,
            outputTokens: 200_000,
            whisperPricePerMinute: 0.006m,
            claudeInputPricePerMillion: 3m,
            claudeOutputPricePerMillion: 15m);

        Assert.Equal(4.509m, total);
    }

    [Fact]
    public void Total_IsZero_WhenNothingConsumed()
    {
        Assert.Equal(0m, AnalysisCost.Total(0, 0, 0, 0.006m, 3m, 15m));
    }
}
