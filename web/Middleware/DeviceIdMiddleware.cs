namespace IskoCheck.Web.Middleware;

public class DeviceIdMiddleware
{
    public const string CookieName = "ic_did";
    public const string ItemsKey = "ic_did";

    private readonly RequestDelegate _next;
    private readonly TimeProvider _time;

    public DeviceIdMiddleware(RequestDelegate next, TimeProvider time)
    {
        _next = next;
        _time = time;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (!context.Request.Cookies.TryGetValue(CookieName, out var deviceId)
            || string.IsNullOrWhiteSpace(deviceId))
        {
            deviceId = Guid.NewGuid().ToString();

            context.Response.Cookies.Append(CookieName, deviceId, new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Expires = _time.GetUtcNow().AddDays(365),
                Path = "/",
                Secure = context.Request.IsHttps
            });
        }

        context.Items[ItemsKey] = deviceId;
        await _next(context);
    }
}