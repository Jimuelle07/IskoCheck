namespace IskoCheck.Web.Middleware;

public class SecurityHeadersMiddleware
{
    // Turnstile loads from challenges.cloudflare.com, admin pin tiles from tile.openstreetmap.org,
    // the campus map's style, tiles, sprites and glyphs from tiles.openfreemap.org (MapLibre fetches
    // them and decodes images through blob: URLs), and Bootstrap CSS embeds data: SVGs.
    // Inline styles stay allowed for third-party widgets.
    public const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self' https://challenges.cloudflare.com; " +
        "style-src 'self' 'unsafe-inline'; img-src 'self' data: blob: https://tile.openstreetmap.org; " +
        "connect-src 'self' https://tiles.openfreemap.org; worker-src 'self'; " +
        "frame-src https://challenges.cloudflare.com; frame-ancestors 'none'; " +
        "form-action 'self'; base-uri 'self'; object-src 'none'";

    private readonly RequestDelegate _next;
    private readonly bool _sendContentSecurityPolicy;

    public SecurityHeadersMiddleware(RequestDelegate next, IHostEnvironment environment)
    {
        _next = next;
        // The Development-only icon gallery uses inline <style> and <script>.
        _sendContentSecurityPolicy = !environment.IsDevelopment();
    }

    public Task InvokeAsync(HttpContext context)
    {
        // Set on start: the exception handler clears headers written before it re-executes.
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            if (_sendContentSecurityPolicy)
            {
                headers.ContentSecurityPolicy = ContentSecurityPolicy;
            }
            return Task.CompletedTask;
        });
        return _next(context);
    }
}
