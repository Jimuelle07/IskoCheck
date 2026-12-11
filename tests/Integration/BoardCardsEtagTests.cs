using System.Net;
using IskoCheck.Web.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

[Collection("Integration")]
public class BoardCardsEtagTests(DatabaseFixture db)
{
    [Fact]
    public async Task Cards_revalidate_without_a_body_and_admin_write_changes_the_etag()
    {
        using var admin = await AdminClientAsync();
        using var anonymous = NewClient();
        await db.ResetBoardCacheAsync();

        using var first = await anonymous.GetAsync("/Board/Cards");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var etag = first.Headers.ETag;
        Assert.NotNull(etag);
        Assert.False(etag.IsWeak);
        Assert.True(first.Headers.CacheControl!.NoCache);
        var original = await first.Content.ReadAsStringAsync();
        Assert.NotEmpty(original);

        using var unchanged = await ConditionalGetAsync(anonymous, etag.ToString());
        Assert.Equal(HttpStatusCode.NotModified, unchanged.StatusCode);
        Assert.Equal(etag, unchanged.Headers.ETag);
        Assert.Empty(await unchanged.Content.ReadAsByteArrayAsync());

        // Also cover revalidation after the server-side entry expires or is evicted.
        await db.ResetBoardCacheAsync();
        using var cold = await ConditionalGetAsync(anonymous, etag.ToString());
        Assert.Equal(HttpStatusCode.NotModified, cold.StatusCode);
        Assert.Empty(await cold.Content.ReadAsByteArrayAsync());

        var name = $"ETag office {Guid.NewGuid():N}";
        using var created = await PostFormAsync(admin, "/Admin/Offices/Create", new()
        {
            ["Name"] = name,
            ["Kind"] = ((int)OfficeKind.Registrar).ToString(),
            ["Building"] = "Main Building",
            ["Latitude"] = "14.598100",
            ["Longitude"] = "121.011200",
            ["SortOrder"] = "1"
        });
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);

        using var changed = await ConditionalGetAsync(anonymous, etag.ToString());
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.NotNull(changed.Headers.ETag);
        Assert.NotEqual(etag, changed.Headers.ETag);
        Assert.Contains(name, await changed.Content.ReadAsStringAsync());
        using var revalidated = await ConditionalGetAsync(anonymous, changed.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.NotModified, revalidated.StatusCode);
        Assert.Empty(await revalidated.Content.ReadAsByteArrayAsync());
    }

    [Theory]
    [InlineData("*")]
    [InlineData("weak")]
    [InlineData("list")]
    public async Task Cards_accept_standard_if_none_match_forms(string form)
    {
        using var client = NewClient();
        await db.ResetBoardCacheAsync();
        using var first = await client.GetAsync("/Board/Cards");
        var etag = first.Headers.ETag!.ToString();
        var condition = form switch
        {
            "weak" => $"W/{etag}",
            "list" => $"\"different\", {etag}",
            _ => "*"
        };
        using var response = await ConditionalGetAsync(client, condition);
        Assert.Equal(HttpStatusCode.NotModified, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
    }

    private static async Task<HttpResponseMessage> ConditionalGetAsync(HttpClient client, string etag)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/Board/Cards");
        request.Headers.TryAddWithoutValidation("If-None-Match", etag);
        return await client.SendAsync(request);
    }

    private HttpClient NewClient() =>
        db.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private async Task<HttpClient> AdminClientAsync()
    {
        var email = $"etag-admin-{Guid.NewGuid():N}@test.local";
        const string password = "Test-Pass1!";
        using (var scope = db.Factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true, IsActive = true };
            Assert.True((await users.CreateAsync(user, password)).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, "Admin")).Succeeded);
        }
        var client = NewClient();
        using var login = await PostFormAsync(client, "/Account/Login",
            new() { ["Email"] = email, ["Password"] = password });
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        return client;
    }

    private static async Task<HttpResponseMessage> PostFormAsync(
        HttpClient client, string path, Dictionary<string, string> fields)
    {
        var html = await client.GetStringAsync(path);
        fields[AntiforgeryHelper.FieldName] = AntiforgeryHelper.ExtractToken(html, path);
        return await client.PostAsync(path, new FormUrlEncodedContent(fields));
    }
}
