using System.Net;

[Collection("Integration")]
public class SkeletonTemplatesTests(DatabaseFixture db)
{
    [Theory]
    [InlineData("/")]
    [InlineData("/Account/Login")]
    public async Task Page_ContainsNavigationSkeletons(string path)
    {
        using var client = db.NewClient();
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();

        foreach (var id in new[] { "sk-board", "sk-details", "sk-map", "sk-page", "sk-table", "sk-form", "sk-window-card" })
            Assert.Equal(1, html.Split($"id=\"{id}\"", StringSplitOptions.None).Length - 1);
        Assert.Contains("src=\"/js/skeleton.js", html);
    }
}
