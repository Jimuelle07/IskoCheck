using IskoCheck.Web.Models;
using IskoCheck.Web.ViewModels.Shared;

public class WindowStatusViewTests
{
    [Theory]
    [InlineData(DisplayState.Open, QueueLevel.NotMoving, true, "Office says open · students report the queue is not moving (3 min ago)")]
    [InlineData(DisplayState.Limited, QueueLevel.Long, true, "Office says limited · students report a long queue (3 min ago)")]
    [InlineData(DisplayState.Open, QueueLevel.Short, true, null)]
    [InlineData(DisplayState.Closed, QueueLevel.Long, true, null)]
    [InlineData(DisplayState.Open, QueueLevel.Long, false, null)]
    [InlineData(DisplayState.Suspended, QueueLevel.NotMoving, true, null)]
    [InlineData(DisplayState.Unconfirmed, QueueLevel.Long, true, null)]
    public void Summary_SeparatesOfficeStatusFromRecentQueue(DisplayState state, QueueLevel level, bool recent, string? expected)
    {
        var view = new WindowStatusView
        {
            State = state,
            StudentReport = new StudentReportView { HasRecentReport = recent, Level = level, AgeText = "3 min ago" }
        };

        Assert.Equal(expected, view.Summary);
    }
}
