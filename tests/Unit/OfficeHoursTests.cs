using IskoCheck.Web.Services;

public class OfficeHoursTests
{
    [TestCase("Tue–Sat, 8:00 AM–5:00 PM", "2 3 4 5 6")]
    [TestCase("Sat-Mon, 9:00 AM - 3:00 PM", "0 1 6")]
    [TestCase("Wed, 1:00 PM–4:00 PM", "3")]
    [TestCase("8:00 AM–5:00 PM", "0 1 2 3 4 5 6")]
    [TestCase("By appointment only", null)]
    [TestCase("Weekdays, 8:00 AM–5:00 PM", null)]
    public void OpenDays_ListsServedDaysSundayFirst(string hours, string? expected)
    {
        Assert.That(OfficeHours.OpenDays(hours), Is.EqualTo(expected));
    }
}
