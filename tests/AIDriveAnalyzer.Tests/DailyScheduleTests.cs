using AIDriveAnalyzer.Tasks;

namespace AIDriveAnalyzer.Tests;

public class DailyScheduleTests
{
    [Fact]
    public void SchedulesLaterToday_WhenRunTimeIsStillAhead()
    {
        var now = new DateTime(2026, 7, 1, 1, 0, 0, DateTimeKind.Utc);
        var delay = DailyAnalysisTask.GetDelayUntilNextRun(now, TimeSpan.FromHours(2));
        Assert.Equal(TimeSpan.FromHours(1), delay);
    }

    [Fact]
    public void SchedulesTomorrow_WhenRunTimeAlreadyPassed()
    {
        var now = new DateTime(2026, 7, 1, 3, 0, 0, DateTimeKind.Utc);
        var delay = DailyAnalysisTask.GetDelayUntilNextRun(now, TimeSpan.FromHours(2));
        Assert.Equal(TimeSpan.FromHours(23), delay);
    }

    [Fact]
    public void SchedulesTomorrow_WhenExactlyAtRunTime()
    {
        var now = new DateTime(2026, 7, 1, 2, 0, 0, DateTimeKind.Utc);
        var delay = DailyAnalysisTask.GetDelayUntilNextRun(now, TimeSpan.FromHours(2));
        Assert.Equal(TimeSpan.FromHours(24), delay);
    }
}
