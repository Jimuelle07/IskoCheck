using System.Security.Cryptography;
using System.Text;
using IskoCheck.Web.Middleware;

namespace IskoCheck.Web.Services;

public class DeviceHasher
{
    public const string DevelopmentSalt = "dev-salt";

    private readonly string _salt;

    public DeviceHasher(
        IConfiguration configuration,
        IHostEnvironment environment,
        ILogger<DeviceHasher> logger)
    {
        var salt = configuration["Device:Salt"];

        if (string.IsNullOrWhiteSpace(salt))
        {
            if (!environment.IsDevelopment())
            {
                throw new InvalidOperationException(
                    "Device:Salt is not configured. Set it in user-secrets or the environment.");
            }

            logger.LogWarning("Device:Salt is not set; using the development fallback salt.");
            salt = DevelopmentSalt;
        }

        _salt = salt;
    }

    public string Hash(string deviceId) => Compute(deviceId, _salt);

    public string HashStudent(string googleSubject)
    {
        ArgumentException.ThrowIfNullOrEmpty(googleSubject);
        return Compute("google:" + googleSubject, _salt);
    }

    public string Hash(HttpContext context)
    {
        if (context.Items[DeviceIdMiddleware.ItemsKey] is not string deviceId)
        {
            throw new InvalidOperationException(
                "No device identifier on this request. DeviceIdMiddleware must run first.");
        }

        return Hash(deviceId);
    }

    public static string Compute(string deviceId, string salt)
    {
        ArgumentException.ThrowIfNullOrEmpty(deviceId);
        ArgumentException.ThrowIfNullOrEmpty(salt);

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(deviceId + salt));
        return Convert.ToHexStringLower(bytes);
    }
}