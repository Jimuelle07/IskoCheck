using IskoCheck.Web.Services;

public class OfficeHoursTests
{
    [Theory]
    [InlineData("Tue–Sat, 8:00 AM–5:00 PM", "2 3 4 5 6")]
    [InlineData("Sat-Mon, 9:00 AM - 3:00 PM", "0 1 6")]
    [InlineData("Wed, 1:00 PM–4:00 PM", "3")]
    [InlineData("8:00 AM–5:00 PM", "0 1 2 3 4 5 6")]
    [InlineData("By appointment only", null)]
    [InlineData("Weekdays, 8:00 AM–5:00 PM", null)]
    public void OpenDays_ListsServedDaysSundayFirst(string hours, string? expected)
    {
        Assert.Equal(expected, OfficeHours.OpenDays(hours));
    }
}
