using AIDriveAnalyzer.Services;

namespace AIDriveAnalyzer.Tests;

public class FrameCountTests
{
    [Fact]
    public void ClampsToMinimum_ForShortClips()
    {
        // 30s / 90s interval => 1 frame, clamped up to the floor of 6.
        var count = FfmpegVideoFrameService.ResolveFrameCount(TimeSpan.FromSeconds(30), 90, 6, 20);
        Assert.Equal(6, count);
    }

    [Fact]
    public void ClampsToMaximum_ForLongVideos()
    {
        // 3h / 90s => 120 frames, clamped down to the ceiling of 20.
        var count = FfmpegVideoFrameService.ResolveFrameCount(TimeSpan.FromHours(3), 90, 6, 20);
        Assert.Equal(20, count);
    }

    [Fact]
    public void ScalesWithDuration_WithinBounds()
    {
        // 15min = 900s / 90s => 10 frames, inside [6, 20].
        var count = FfmpegVideoFrameService.ResolveFrameCount(TimeSpan.FromMinutes(15), 90, 6, 20);
        Assert.Equal(10, count);
    }

    [Fact]
    public void TreatsNonPositiveInterval_AsOneSecond()
    {
        // Interval <= 0 must not divide-by-zero; falls back to 1s and clamps to the max.
        var count = FfmpegVideoFrameService.ResolveFrameCount(TimeSpan.FromSeconds(100), 0, 6, 20);
        Assert.Equal(20, count);
    }
}
