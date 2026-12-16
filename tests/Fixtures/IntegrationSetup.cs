[SetUpFixture]
public class IntegrationSetup
{
    private static readonly Lazy<Task<DatabaseFixture>> Fixture = new(async () =>
    {
        var f = new DatabaseFixture();
        await f.InitializeAsync();
        return f;
    });

    public static Task<DatabaseFixture> GetAsync() => Fixture.Value;

    [OneTimeTearDown]
    public async Task TearDownAsync()
    {
        if (Fixture.IsValueCreated) await (await Fixture.Value).DisposeAsync();
    }
}
