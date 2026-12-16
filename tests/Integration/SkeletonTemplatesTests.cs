using System.Net;

public class SkeletonTemplatesTests
{
    private DatabaseFixture db = null!;

    [OneTimeSetUp]
    public async Task InitDatabaseAsync() => db = await IntegrationSetup.GetAsync();

    [TestCase("/")]
    [TestCase("/Account/Login")]
    public async Task Page_ContainsNavigationSkeletons(string path)
    {
        using var client = db.NewClient();
        using var response = await client.GetAsync(path);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var html = await response.Content.ReadAsStringAsync();

        foreach (var id in new[] { "sk-board", "sk-details", "sk-map", "sk-page", "sk-table", "sk-form", "sk-window-card" })
            Assert.That(html.Split($"id=\"{id}\"", StringSplitOptions.None).Length - 1, Is.EqualTo(1));
        Assert.That(html, Does.Contain("src=\"/js/skeleton.js"));
    }
}
