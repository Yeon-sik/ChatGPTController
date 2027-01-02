using System.Security.Cryptography;
using System.Text;

namespace ExperimentController;

public sealed class Settings
{
    public string Password { get; }
    public string Root { get; }
    public int Port { get; }
    public string? Remote { get; }
    public bool Test { get; }
    internal string? IOSReadKey { get; }
    internal bool IncludeIOSFleet { get; }

    public Settings(string? installedPassword = null)
    {
        static string? Env(string key) => Environment.GetEnvironmentVariable("EXP_" + key)?.Trim() is {Length:>0} s ? s : null;
        Test = (Env("MODE") ?? "TEST") switch
        {
            "TEST" => true, "LIVE" => false, _ => throw new InvalidOperationException("EXP_MODE must be TEST or LIVE.")
        };
        if (!int.TryParse(Env("PORT") ?? "5138", out var port) || port is < 1024 or > 65535)
            throw new InvalidOperationException("Invalid EXP_PORT.");
        Port = port;
        Root = Path.Combine(Env("DATA_ROOT") ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YeonsikPresence", "Experiments"),
            Test ? "test" : "live");
        if (!Path.IsPathFullyQualified(Root) || Root.StartsWith('\\') ||
            new Archive.DriveFolder(Root, Env("DRIVE_FOLDER")).OverlapsStorage)
            throw new InvalidOperationException("Use a local, absolute data path outside the Drive directory.");
        Password = (installedPassword ?? Env("ADMIN_PASSWORD")) is {Length: >= 20 and <= 200} password ? password :
            throw new InvalidOperationException("Set EXP_ADMIN_PASSWORD (20-200 characters) or use Start-Experiment.ps1.");
        if (Env("REMOTE_ORIGIN") is string origin)
        {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
                uri.IsLoopback || uri.GetLeftPart(UriPartial.Authority) != origin || uri.UserInfo.Length != 0)
                throw new InvalidOperationException("EXP_REMOTE_ORIGIN must be an exact HTTPS origin without path or trailing slash.");
            Remote = origin;
        }
        if (!Test && Env("IOS_READ_KEY") is string key)
        {
            if (Remote is null || key.Length is < 32 or > 128 || key == Password ||
                !key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') || key.Distinct().Count() < 12)
                throw new InvalidOperationException("iOS requires EXP_REMOTE_ORIGIN and an independent random 32-128 character URL-safe EXP_IOS_READ_KEY.");
            IOSReadKey = key;
            IncludeIOSFleet = Env("IOS_INCLUDE_FLEET") == "1";
        }
    }
}

public record Login(string Password);

public sealed class Access(Settings settings)
{
    const string Cookie = "exp-session";
    record Session(string Csrf, DateTimeOffset Until);
    readonly Dictionary<string, Session> sessions = [];
    readonly Queue<DateTimeOffset> failures = new();
    static string RandomId() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    static bool Equal(string? a, string b) => CryptographicOperations.FixedTimeEquals(
        SHA256.HashData(Encoding.UTF8.GetBytes(a ?? "")), SHA256.HashData(Encoding.UTF8.GetBytes(b)));

    public async Task Check(HttpContext ctx, RequestDelegate next)
    {
        var request = ctx.Request;
        var headers = ctx.Response.Headers;
        headers.CacheControl = "no-store";
        headers["X-Content-Type-Options"] = "nosniff";
        headers["Referrer-Policy"] = "no-referrer";
        headers["Content-Security-Policy"] = "default-src 'self'; frame-ancestors 'none'; base-uri 'none'; object-src 'none'; form-action 'self'; style-src 'self' 'unsafe-inline'";
        var local = request.Host.Value == $"127.0.0.1:{settings.Port}" || request.Host.Value == $"localhost:{settings.Port}";
        var origin = (local ? "http://" : "https://") + request.Host.Value;
        if (!local && origin != settings.Remote) { ctx.Response.StatusCode = 403; return; }
        if (!request.Path.StartsWithSegments("/api"))
        {
            // Only the local desktop needs to distinguish a running process from edited settings.
            if (local && HttpMethods.IsGet(request.Method) && request.Path == "/")
                headers["X-Experiment-Mode"] = settings.Test ? "TEST" : "LIVE";
            if (request.Path.Value is "/" or "/index.html" or "/style.css" or "/app.js" or "/shared.js"
                or "/finance.js" or "/archive.js" or "/views.js" or "/icon.svg") await next(ctx);
            else ctx.Response.StatusCode = 404;
            return;
        }
        bool post = HttpMethods.IsPost(request.Method);
        if ((post && (!request.HasJsonContentType() || request.Headers["X-Experiment"] != "1")) ||
            (request.Headers.TryGetValue("Origin", out var supplied) && supplied != origin))
        {
            ctx.Response.StatusCode = 403;
            return;
        }
        // The native client has a separate two-route scope. It never consumes or issues web sessions.
        if (request.Path.StartsWithSegments("/api/ios"))
        {
            var target = (HttpMethods.IsGet(request.Method) && request.Path.Value == "/api/ios/fleet") ||
                         (post && request.Path.Value == "/api/ios/fleet/refresh");
            if (!target || settings.IOSReadKey is null) { ctx.Response.StatusCode = 404; return; }
            // Kestrel is loopback-only. Serve terminates HTTPS and preserves the original Host.
            if (local || origin != settings.Remote || request.QueryString.HasValue ||
                request.Headers.ContainsKey("Cookie") ||
                (request.Headers.TryGetValue("X-Forwarded-Proto", out var proto) && proto != "https"))
            {
                ctx.Response.StatusCode = 403;
                return;
            }
            var authorization = request.Headers.Authorization;
            if (authorization.Count != 1 || !Equal(authorization[0], "Bearer " + settings.IOSReadKey))
            {
                ctx.Response.StatusCode = 401;
                return;
            }
            await next(ctx);
            return;
        }
        if (request.Headers.ContainsKey("Authorization")) { ctx.Response.StatusCode = 403; return; }
        var now = DateTimeOffset.UtcNow;
        var key = request.Cookies[Cookie] ?? "";
        var options = new CookieOptions { HttpOnly = true, Secure = !local, SameSite = SameSiteMode.Strict, Path = "/api" };
        lock (sessions)
        {
            foreach (var entry in sessions.Where(x => x.Value.Until <= now).ToArray()) sessions.Remove(entry.Key);
            while (failures.TryPeek(out var at) && at < now.AddMinutes(-1)) failures.Dequeue();
        }
        if (post && request.Path == "/api/login")
        {
            var login = await request.ReadFromJsonAsync<Login>();
            lock (sessions)
            {
                if (failures.Count >= 8) { ctx.Response.StatusCode = 429; return; }
                if (!Equal(login?.Password, settings.Password))
                {
                    failures.Enqueue(now);
                    ctx.Response.StatusCode = 401;
                    return;
                }
                sessions.Remove(key);
                if (sessions.Count >= 16) sessions.Remove(sessions.MinBy(x => x.Value.Until).Key);
                key = RandomId();
                sessions[key] = new(RandomId(), now.AddHours(8));
            }
            ctx.Response.Cookies.Append(Cookie, key, options);
            await ctx.Response.WriteAsJsonAsync(new { ok = true });
            return;
        }
        lock (sessions)
        {
            if (!sessions.TryGetValue(key, out var session)) { ctx.Response.StatusCode = 401; return; }
            if (post && !Equal(request.Headers["X-CSRF"], session.Csrf)) { ctx.Response.StatusCode = 403; return; }
            ctx.Response.Headers["X-CSRF"] = session.Csrf;
            if (post && request.Path == "/api/logout")
            {
                sessions.Remove(key);
                ctx.Response.Cookies.Delete(Cookie, options);
                ctx.Response.StatusCode = 204;
                return;
            }
        }
        await next(ctx);
    }
}
