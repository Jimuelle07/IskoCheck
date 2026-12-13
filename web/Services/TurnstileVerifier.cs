using System.Text.Json;
using Microsoft.Extensions.Options;

namespace IskoCheck.Web.Services;

public sealed class TurnstileOptions
{
    public const string TestSiteKey = "1x00000000000000000000AA";
    public const string TestSecretKey = "1x0000000000000000000000000000000AA";

    public string SiteKey { get; set; } = string.Empty;
    public string SecretKey { get; set; } = string.Empty;
}

public sealed class StudentAuthOptions
{
    public bool GoogleEnabled { get; init; }
}

public sealed class TurnstileVerifier(
    IHttpClientFactory httpClientFactory,
    IOptions<TurnstileOptions> options)
{
    public const string HttpClientName = "turnstile";

    public async Task<bool> VerifyAsync(string? response, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(response))
        {
            return false;
        }

        try
        {
            using var content = new FormUrlEncodedContent(
            [
                new KeyValuePair<string, string>("secret", options.Value.SecretKey),
                new KeyValuePair<string, string>("response", response)
            ]);
            using var verification = await httpClientFactory.CreateClient("turnstile")
                .PostAsync("https://challenges.cloudflare.com/turnstile/v0/siteverify", content, cancellationToken);
            verification.EnsureSuccessStatusCode();
            await using var stream = await verification.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            return document.RootElement.TryGetProperty("success", out var success)
                && success.ValueKind == JsonValueKind.True;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
