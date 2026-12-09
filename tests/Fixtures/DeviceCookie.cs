using IskoCheck.Web.Services;
using IskoCheck.Web.Middleware;

public static class DeviceCookie
{
    // The ic_did value from the response that first issued it (a client's first request).
    public static string From(HttpResponseMessage response) =>
        response.Headers.GetValues("Set-Cookie")
            .Single(v => v.StartsWith($"{DeviceIdMiddleware.CookieName}=", StringComparison.Ordinal))
            .Split(';', 2)[0].Split('=', 2)[1];
}
