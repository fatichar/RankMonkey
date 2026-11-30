using System.Threading.Channels;
using RankMonkey.Web.Data;

namespace RankMonkey.Web.Services;

/// <summary>
/// Page-view events are written in the background, in batches, so opening a page never waits
/// for a database write. Events still queued when the app stops are written before it exits.
/// </summary>
public class EventQueue(IServiceScopeFactory scopes, ILogger<EventQueue> logger) : BackgroundService
{
    private const int MaxBatch = 200;
    private readonly Channel<Event> events = Channel.CreateBounded<Event>(
        new BoundedChannelOptions(10_000) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    public void Add(Event e) => events.Writer.TryWrite(e);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (await events.Reader.WaitToReadAsync(stoppingToken))
                await Flush();
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        await Flush();
    }

    private async Task Flush()
    {
        var batch = new List<Event>();
        while (batch.Count < MaxBatch && events.Reader.TryRead(out var e)) batch.Add(e);
        if (batch.Count == 0) return;
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            db.Events.AddRange(batch);
            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not record {Count} page events", batch.Count);
        }
    }
}
