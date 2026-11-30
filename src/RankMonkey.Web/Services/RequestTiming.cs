using System.Diagnostics;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using RankMonkey.Web.Data;

namespace RankMonkey.Web.Services;

/// <summary>
/// How long the server takes per request. Every page gets a Server-Timing header (visible in the
/// browser's network panel), and slow requests are logged so they show up in the service journal.
/// </summary>
public static class RequestTiming
{
    public const int SlowMs = 500;

    public static async Task Measure(HttpContext ctx, RequestDelegate next)
    {
        var started = Stopwatch.GetTimestamp();
        ctx.Response.OnStarting(() =>
        {
            ctx.Response.Headers["Server-Timing"] = $"app;dur={Stopwatch.GetElapsedTime(started).TotalMilliseconds:0}";
            return Task.CompletedTask;
        });

        await next(ctx);

        var ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (ms >= SlowMs)
        {
            // The path only: query strings can carry share codes.
            var logger = ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("RankMonkey.Timing");
            logger.LogWarning("Slow request {Method} {Path} {Status} took {Ms:0} ms",
                ctx.Request.Method, ctx.Request.Path.Value, ctx.Response.StatusCode, ms);
        }
    }

    /// <summary>
    /// After a restart, the first visit to each kind of page pays for compiling its code and database
    /// queries. Visit a real group and stat page once, as a bot so it isn't counted, before people do.
    /// </summary>
    public static void WarmUpAfterStart(WebApplication app) =>
        app.Lifetime.ApplicationStarted.Register(() => _ = Task.Run(async () =>
        {
            var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("RankMonkey.Timing");
            try
            {
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses
                    .Select(a => a.Replace("://+", "://127.0.0.1").Replace("://*", "://127.0.0.1").Replace("://0.0.0.0", "://127.0.0.1").Replace("://[::]", "://127.0.0.1"))
                    .FirstOrDefault(a => a.StartsWith("http://", StringComparison.Ordinal));
                if (address is null) return;

                string? group, stat;
                using (var scope = app.Services.CreateScope())
                {
                    var db = scope.ServiceProvider.GetRequiredService<AppDb>();
                    var s = await db.Stats.Where(x => x.ArchivedAt == null).OrderByDescending(x => x.Id)
                        .Join(db.Groups, x => x.GroupId, g => g.Id, (x, g) => new { g.Slug, x.Id }).FirstOrDefaultAsync();
                    if (s is null) return;
                    group = $"/g/{s.Slug}";
                    stat = $"/g/{s.Slug}/s/{s.Id}";
                }

                using var http = new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(30) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd("RankMonkey-warmup-bot");
                foreach (var path in new[] { "/", group, stat, "/discover" })
                {
                    var started = Stopwatch.GetTimestamp();
                    using var response = await http.GetAsync(path);
                    logger.LogInformation("Warm-up {Path} {Status} in {Ms:0} ms",
                        path.StartsWith("/g/", StringComparison.Ordinal) ? "/g/…" : path, (int)response.StatusCode,
                        Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Warm-up after start failed");
            }
        }));
}
