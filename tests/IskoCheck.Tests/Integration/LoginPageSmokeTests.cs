[Collection("Integration")]
public class LoginPageSmokeTests(DatabaseFixture db)
{
    [Fact]
    public async Task Login_page_returns_success()
    {
        var client = db.Factory.CreateClient();
        var response = await client.GetAsync("/Identity/Account/Login"); // your real login path
        response.EnsureSuccessStatusCode();
    }
}