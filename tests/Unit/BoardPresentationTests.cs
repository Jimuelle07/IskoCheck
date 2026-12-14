using IskoCheck.Web.ViewModels.Board;
using IskoCheck.Web.ViewModels.Shared;

public class BoardPresentationTests
{
    [Theory]
    [InlineData("Registrar's Office", "registrar-s-office")]
    [InlineData("  CASHIER / Payments  ", "cashier-payments")]
    [InlineData("Médical & Dental", "m-dical-dental")]
    [InlineData("---", "")]
    public void OfficeSlug_PreservesBoardAnchors(string name, string expected)
    {
        var office = new OfficeGroupViewModel(name, []);

        Assert.Equal(expected, office.Slug);
    }

    [Theory]
    [InlineData("Window 1 – Records", "Window 1", "Records")]
    [InlineData("Window 2 - Payment", "Window 2", "Payment")]
    [InlineData("One - Two – Three", "One", "Two – Three")]
    [InlineData("One – Two - Three", "One", "Two - Three")]
    [InlineData("Walk-in", null, "Walk-in")]
    [InlineData(" – Records", "", "Records")]
    [InlineData("", null, "")]
    public void CardTitle_SplitsAtFirstSpacedSeparator(string name, string? number, string title)
    {
        var card = new BoardCardViewModel { WindowName = name };

        Assert.Equal(number, card.CardTitleNumber);
        Assert.Equal(title, card.CardTitleName);
    }

    [Theory]
    [InlineData("Window 1 – Records Request", true)]
    [InlineData("window 12 - Clearance", true)]
    [InlineData("Window1 – Records", true)]
    [InlineData("Budget and Management Section – Technical", false)]
    [InlineData("Window A – Records", false)]
    [InlineData("Window 1 Annex – Records", false)]
    [InlineData("Walk-in", false)]
    public void CardTitle_PutsNameFirstOnlyForWindowNumbers(string name, bool expected)
    {
        Assert.Equal(expected, new BoardCardViewModel { WindowName = name }.TitleNumberAfterName);
    }

    [Fact]
    public void OfficeGroups_KeepOfficeOrderAndEnumSummaryOrder()
    {
        var board = new BoardViewModel
        {
            OfficeGroups =
            [
                new("Registrar", [
                    Card("Registrar", DisplayState.Unconfirmed),
                    Card("Registrar", DisplayState.Open),
                    Card("Registrar", DisplayState.Open)]),
                new("Cashier", [Card("Cashier", DisplayState.Closed)]),
                new("New office", [])
            ]
        };

        var offices = board.OfficeGroups.ToList();
        Assert.Equal(["Registrar", "Cashier", "New office"], offices.Select(office => office.Name));
        Assert.Empty(offices[2].Windows);
        Assert.Empty(offices[2].StateCounts);
        Assert.Equal(
            [new OfficeStateCount(DisplayState.Open, 2), new OfficeStateCount(DisplayState.Unconfirmed, 1)],
            offices[0].StateCounts);
        Assert.Equal("unconfirmed today", offices[0].StateCounts[1].Label);
        Assert.Equal("open", offices[0].StateCounts[0].CssName);
    }

    private static BoardCardViewModel Card(string office, DisplayState state) => new()
    {
        OfficeName = office,
        Status = new WindowStatusView { State = state }
    };
}
