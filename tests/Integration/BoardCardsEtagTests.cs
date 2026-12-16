using System.Net;
using IskoCheck.Web.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

public class BoardCardsEtagTests
{
    private DatabaseFixture db = null!;

    [OneTimeSetUp]
    public async Task InitDatabaseAsync() => db = await IntegrationSetup.GetAsync();

    [Test]
    public async Task Cards_revalidate_without_a_body_and_admin_write_changes_the_etag()
    {
        using var admin = await AdminClientAsync();
        using var anonymous = NewClient();
        await db.ResetBoardCacheAsync();

        using var first = await anonymous.GetAsync("/Board/Cards");
        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var etag = first.Headers.ETag;
        Assert.That(etag, Is.Not.Null);
        Assert.That(etag!.IsWeak, Is.False);
        Assert.That(first.Headers.CacheControl!.NoCache, Is.True);
        var original = await first.Content.ReadAsStringAsync();
        Assert.That(original, Is.Not.Empty);

        using var unchanged = await ConditionalGetAsync(anonymous, etag.ToString());
        Assert.That(unchanged.StatusCode, Is.EqualTo(HttpStatusCode.NotModified));
        Assert.That(unchanged.Headers.ETag, Is.EqualTo(etag));
        Assert.That(await unchanged.Content.ReadAsByteArrayAsync(), Is.Empty);

        // Also cover revalidation after the server-side entry expires or is evicted.
        await db.ResetBoardCacheAsync();
        using var cold = await ConditionalGetAsync(anonymous, etag.ToString());
        Assert.That(cold.StatusCode, Is.EqualTo(HttpStatusCode.NotModified));
        Assert.That(await cold.Content.ReadAsByteArrayAsync(), Is.Empty);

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
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));

        using var changed = await ConditionalGetAsync(anonymous, etag.ToString());
        Assert.That(changed.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(changed.Headers.ETag, Is.Not.Null);
        Assert.That(changed.Headers.ETag, Is.Not.EqualTo(etag));
        Assert.That(await changed.Content.ReadAsStringAsync(), Does.Contain(name));
        using var revalidated = await ConditionalGetAsync(anonymous, changed.Headers.ETag!.ToString());
        Assert.That(revalidated.StatusCode, Is.EqualTo(HttpStatusCode.NotModified));
        Assert.That(await revalidated.Content.ReadAsByteArrayAsync(), Is.Empty);
    }

    [TestCase("*")]
    [TestCase("weak")]
    [TestCase("list")]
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
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotModified));
        Assert.That(await response.Content.ReadAsByteArrayAsync(), Is.Empty);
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
            Assert.That((await users.CreateAsync(user, password)).Succeeded, Is.True);
            Assert.That((await users.AddToRoleAsync(user, "Admin")).Succeeded, Is.True);
        }
        var client = NewClient();
        using var login = await PostFormAsync(client, "/Account/Login",
            new() { ["Email"] = email, ["Password"] = password });
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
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
