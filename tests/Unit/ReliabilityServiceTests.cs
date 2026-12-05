using IskoCheck.Web.Models;
using IskoCheck.Web.Services;

public class ReliabilityServiceTests
{
    private static readonly DateOnly Today = new(2026, 11, 23);
    private const int OfficeId = 1;
    private const int OtherOfficeId = 2;

    private static string Compute(IEnumerable<Confirmation> confirmations) =>
        ReliabilityService.Compute(confirmations, OfficeId, Today);

    private static Confirmation MakeConfirmation(
        DateOnly serviceDate,
        bool matched,
        int officeId = OfficeId,
        int windowId = 1,
        bool isActive = true) => new()
        {
            ServiceWindowId = windowId,
            ServiceDate = serviceDate,
            Matched = matched,
            ServiceWindow = new ServiceWindow
            {
                Id = windowId,
                OfficeId = officeId,
                IsActive = isActive
            }
        };

    [Fact]
    public void Reliability_UnderFiveConfirmations_ShowsNotEnough()
    {
        var confirmations = new[]
        {
            MakeConfirmation(Today, true),
            MakeConfirmation(Today.AddDays(-1), true),
            MakeConfirmation(Today.AddDays(-10), false),
            MakeConfirmation(Today.AddDays(-20), true),
            MakeConfirmation(Today.AddDays(-31), true)
        };

        Assert.Equal("Not enough confirmations yet", Compute(confirmations));
    }

    [Fact]
    public void Reliability_NewConfirmation_UpdatesPercentage()
    {
        var confirmations = new List<Confirmation>
        {
            MakeConfirmation(Today, true),
            MakeConfirmation(Today.AddDays(-1), true),
            MakeConfirmation(Today.AddDays(-10), false),
            MakeConfirmation(Today.AddDays(-20), true),
            MakeConfirmation(Today.AddDays(-29), false),
            MakeConfirmation(Today.AddDays(-31), true)
        };

        Assert.Equal(
            "60% matched \u00B7 5 confirmations, last 30 days",
            Compute(confirmations));

        confirmations.Add(MakeConfirmation(Today, true));

        Assert.Equal(
            "67% matched \u00B7 6 confirmations, last 30 days",
            Compute(confirmations));
    }

    [Fact]
    public void Reliability_ConfirmationExactlyThirtyServiceDaysOld_IsIncluded()
    {
        var confirmations = new List<Confirmation>
        {
            MakeConfirmation(Today, true),
            MakeConfirmation(Today.AddDays(-1), true),
            MakeConfirmation(Today.AddDays(-10), false),
            MakeConfirmation(Today.AddDays(-20), false),
            MakeConfirmation(Today.AddDays(-30), true)
        };

        Assert.Equal(
            "60% matched \u00B7 5 confirmations, last 30 days",
            Compute(confirmations));

        confirmations[^1] = MakeConfirmation(Today.AddDays(-31), true);

        Assert.Equal("Not enough confirmations yet", Compute(confirmations));
    }

    [Fact]
    public void Reliability_AggregatesAllActiveWindowsOfTheOffice()
    {
        var confirmations = new[]
        {
            MakeConfirmation(Today, true, windowId: 1),
            MakeConfirmation(Today.AddDays(-1), true, windowId: 1),
            MakeConfirmation(Today.AddDays(-2), false, windowId: 1),
            MakeConfirmation(Today.AddDays(-3), true, windowId: 2),
            MakeConfirmation(Today.AddDays(-4), false, windowId: 2),
            MakeConfirmation(Today.AddDays(-5), true, windowId: 3, isActive: false)
        };

        Assert.Equal(
            "60% matched \u00B7 5 confirmations, last 30 days",
            Compute(confirmations));
    }

    [Fact]
    public void Reliability_OtherOfficeConfirmations_AreNotCounted()
    {
        var confirmations = new List<Confirmation>
        {
            MakeConfirmation(Today, false),
            MakeConfirmation(Today.AddDays(-1), false),
            MakeConfirmation(Today.AddDays(-2), false),
            MakeConfirmation(Today.AddDays(-3), false),
            MakeConfirmation(Today, true, officeId: OtherOfficeId, windowId: 2),
            MakeConfirmation(Today.AddDays(-1), true, officeId: OtherOfficeId, windowId: 2),
            MakeConfirmation(Today.AddDays(-2), true, officeId: OtherOfficeId, windowId: 2),
            MakeConfirmation(Today.AddDays(-3), true, officeId: OtherOfficeId, windowId: 2),
            MakeConfirmation(Today.AddDays(-4), true, officeId: OtherOfficeId, windowId: 2)
        };

        Assert.Equal("Not enough confirmations yet", Compute(confirmations));

        confirmations.Add(MakeConfirmation(Today, true));

        Assert.Equal(
            "20% matched \u00B7 5 confirmations, last 30 days",
            Compute(confirmations));
    }

    [Fact]
    public void Reliability_RoundsToWholeNumber()
    {
        var confirmations = new[]
        {
            MakeConfirmation(Today, true),
            MakeConfirmation(Today.AddDays(-1), false),
            MakeConfirmation(Today.AddDays(-10), false),
            MakeConfirmation(Today.AddDays(-20), false),
            MakeConfirmation(Today.AddDays(-29), false),
            MakeConfirmation(Today.AddDays(-30), false)
        };

        Assert.Equal(
            "17% matched \u00B7 6 confirmations, last 30 days",
            Compute(confirmations));
    }
}
