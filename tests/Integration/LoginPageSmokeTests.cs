public class LoginPageSmokeTests
{
    private DatabaseFixture db = null!;

    [OneTimeSetUp]
    public async Task InitDatabaseAsync() => db = await IntegrationSetup.GetAsync();

    [Test]
    public async Task Icon_sheet_is_not_exposed_outside_development()
    {
        using var client = db.NewClient();
        using var response = await client.GetAsync("/design/icons");

        Assert.That(response.StatusCode, Is.EqualTo(System.Net.HttpStatusCode.NotFound));
        Assert.That(await response.Content.ReadAsStringAsync(), Does.Not.Contain("Folded campus"));
    }

    [Test]
    public async Task Login_page_returns_success()
    {
        var client = db.Factory.CreateClient();
        var response = await client.GetAsync("/Account/Login");
        response.EnsureSuccessStatusCode();
    }
}