using Microsoft.AspNetCore.Localization;

namespace IskoCheck.Web.Services;

public static class CultureCookie
{
    public static readonly string Name = CookieRequestCultureProvider.DefaultCookieName;

    public static string ValueFor(string culture) =>
        CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(culture));

    public static void Append(HttpContext context, string culture) =>
        context.Response.Cookies.Append(Name, ValueFor(culture), new CookieOptions
        {
            Expires = DateTimeOffset.UtcNow.AddYears(1),
            SameSite = SameSiteMode.Lax,
            Secure = context.Request.IsHttps,
            IsEssential = true
        });
}
