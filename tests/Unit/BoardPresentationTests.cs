using IskoCheck.Web.ViewModels.Board;
using IskoCheck.Web.ViewModels.Shared;

public class BoardPresentationTests
{
    [TestCase("Registrar's Office", "registrar-s-office")]
    [TestCase("  CASHIER / Payments  ", "cashier-payments")]
    [TestCase("Médical & Dental", "m-dical-dental")]
    [TestCase("---", "")]
    public void OfficeSlug_PreservesBoardAnchors(string name, string expected)
    {
        var office = new OfficeGroupViewModel(name, []);

        Assert.That(office.Slug, Is.EqualTo(expected));
    }

    [TestCase("Window 1 – Records", "Window 1", "Records")]
    [TestCase("Window 2 - Payment", "Window 2", "Payment")]
    [TestCase("One - Two – Three", "One", "Two – Three")]
    [TestCase("One – Two - Three", "One", "Two - Three")]
    [TestCase("Walk-in", null, "Walk-in")]
    [TestCase(" – Records", "", "Records")]
    [TestCase("", null, "")]
    public void CardTitle_SplitsAtFirstSpacedSeparator(string name, string? number, string title)
    {
        var card = new BoardCardViewModel { WindowName = name };

        Assert.That(card.CardTitleNumber, Is.EqualTo(number));
        Assert.That(card.CardTitleName, Is.EqualTo(title));
    }

    [TestCase("Window 1 – Records Request", true)]
    [TestCase("window 12 - Clearance", true)]
    [TestCase("Window1 – Records", true)]
    [TestCase("Budget and Management Section – Technical", false)]
    [TestCase("Window A – Records", false)]
    [TestCase("Window 1 Annex – Records", false)]
    [TestCase("Walk-in", false)]
    public void CardTitle_PutsNameFirstOnlyForWindowNumbers(string name, bool expected)
    {
        Assert.That(new BoardCardViewModel { WindowName = name }.TitleNumberAfterName, Is.EqualTo(expected));
    }

    [Test]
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
        Assert.That(offices.Select(office => office.Name), Is.EqualTo(["Registrar", "Cashier", "New office"]));
        Assert.That(offices[2].Windows, Is.Empty);
        Assert.That(offices[2].StateCounts, Is.Empty);
        Assert.That(offices[0].StateCounts, Is.EqualTo([new OfficeStateCount(DisplayState.Open, 2), new OfficeStateCount(DisplayState.Unconfirmed, 1)]));
        Assert.That(offices[0].StateCounts[1].Label, Is.EqualTo("unconfirmed today"));
        Assert.That(offices[0].StateCounts[0].CssName, Is.EqualTo("open"));
    }

    private static BoardCardViewModel Card(string office, DisplayState state) => new()
    {
        OfficeName = office,
        Status = new WindowStatusView { State = state }
    };
}
