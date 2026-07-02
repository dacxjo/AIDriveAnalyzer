using AIDriveAnalyzer.Services;

namespace AIDriveAnalyzer.Tests;

public class RetryPolicyTests
{
    [Theory]
    [InlineData(1, 3, false)]
    [InlineData(2, 3, false)]
    [InlineData(3, 3, true)]   // reached the cap
    [InlineData(4, 3, true)]   // past the cap
    public void AbandonsOnceAttemptsReachTheCap(int attemptCount, int maxAttempts, bool expected)
    {
        Assert.Equal(expected, DriveAnalyzerOrchestrator.ShouldAbandon(attemptCount, maxAttempts));
    }

    [Theory]
    [InlineData(5, 0)]
    [InlineData(100, 0)]
    public void NeverAbandons_WhenMaxAttemptsIsZero(int attemptCount, int maxAttempts)
    {
        Assert.False(DriveAnalyzerOrchestrator.ShouldAbandon(attemptCount, maxAttempts));
    }
}
