using IskoCheck.Web.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using IskoCheck.Web.Middleware;

public class DeviceHasherTests
{
    [Test]
    public void Compute_ReturnsSixtyFourLowercaseHexCharacters()
    {
        var hash = DeviceHasher.Compute("device-1", "test-salt");

        Assert.That(hash.Length, Is.EqualTo(64));
        Assert.That(hash, Does.Match("^[0-9a-f]{64}$"));
    }

    [Test]
    public void Compute_SameInputs_GiveTheSameHash()
    {
        Assert.That(DeviceHasher.Compute("device-1", "test-salt"), Is.EqualTo(DeviceHasher.Compute("device-1", "test-salt")));
    }

    [Test]
    public void Compute_DifferentDeviceId_GivesADifferentHash()
    {
        Assert.That(DeviceHasher.Compute("device-2", "test-salt"), Is.Not.EqualTo(DeviceHasher.Compute("device-1", "test-salt")));
    }

    [Test]
    public void Compute_DifferentSalt_GivesADifferentHash()
    {
        Assert.That(DeviceHasher.Compute("device-1", "other-salt"), Is.Not.EqualTo(DeviceHasher.Compute("device-1", "test-salt")));
    }

    [Test]
    public void Compute_ConcatenatesIdAndSaltThenHashesWithSha256()
    {
        Assert.That(DeviceHasher.Compute("a", "bc"), Is.EqualTo("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"));
    }

    [Test]
    public void Constructor_InDevelopmentWithoutSalt_LogsWarningAndUsesDevSalt()
    {
        var logger = new CapturingLogger<DeviceHasher>();

        var hasher = new DeviceHasher(Config(null), new FakeEnvironment(Environments.Development), logger);

        Assert.That(logger.Levels, Does.Contain(LogLevel.Warning));
        Assert.That(hasher.Hash("device-1"), Is.EqualTo(DeviceHasher.Compute("device-1", "dev-salt")));
    }

    [Test]
    public void Constructor_OutsideDevelopmentWithoutSalt_Throws()
    {
        Assert.Throws<InvalidOperationException>(() =>
            new DeviceHasher(
                Config(null),
                new FakeEnvironment(Environments.Production),
                new CapturingLogger<DeviceHasher>()));
    }

    [Test]
    public void Constructor_WithSalt_UsesItAndDoesNotWarn()
    {
        var logger = new CapturingLogger<DeviceHasher>();

        var hasher = new DeviceHasher(Config("test-salt"), new FakeEnvironment(Environments.Development), logger);

        Assert.That(logger.Levels, Is.Empty);
        Assert.That(hasher.Hash("device-1"), Is.EqualTo(DeviceHasher.Compute("device-1", "test-salt")));
    }

    [Test]
    public void Hash_FromContext_UsesTheIdentifierInItems()
    {
        var hasher = new DeviceHasher(
            Config("test-salt"),
            new FakeEnvironment(Environments.Development),
            new CapturingLogger<DeviceHasher>());
        var context = new DefaultHttpContext();
        context.Items[DeviceIdMiddleware.ItemsKey] = "device-1";

        Assert.That(hasher.Hash(context), Is.EqualTo(DeviceHasher.Compute("device-1", "test-salt")));
    }

    [Test]
    public void Hash_FromContextWithoutIdentifier_Throws()
    {
        var hasher = new DeviceHasher(
            Config("test-salt"),
            new FakeEnvironment(Environments.Development),
            new CapturingLogger<DeviceHasher>());

        Assert.Throws<InvalidOperationException>(() => hasher.Hash(new DefaultHttpContext()));
    }

    private static IConfiguration Config(string? salt) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(salt is null
                ? new Dictionary<string, string?>()
                : new Dictionary<string, string?> { ["Device:Salt"] = salt })
            .Build();

    private sealed class FakeEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "IskoCheck.Tests";
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<LogLevel> Levels { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) => Levels.Add(logLevel);
    }
}