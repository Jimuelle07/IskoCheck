[Collection("Integration")]
public class LoginPageSmokeTests(DatabaseFixture db)
{
    [Fact]
    public async Task Icon_sheet_is_not_exposed_outside_development()
    {
        using var client = db.NewClient();
        using var response = await client.GetAsync("/design/icons");

        Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
        Assert.DoesNotContain("Folded campus", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Login_page_returns_success()
    {
        var client = db.Factory.CreateClient();
        var response = await client.GetAsync("/Account/Login");
        response.EnsureSuccessStatusCode();
    }
}