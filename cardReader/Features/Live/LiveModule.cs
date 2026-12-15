using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;
using CardReaderAPI.Features.Access.Events;

namespace CardReaderAPI.Features.Live
{
    // Panele anlık gönderilen olay (JSON: cardUid, userName, granted, reason, time, deviceName)
    public sealed record LiveAccessMessage(string CardUid, string? UserName, bool Granted, string Reason, DateTime Time, string? DeviceName);

    // Açık panel bağlantılarına olay dağıtır
    public sealed class LiveFeed
    {
        private readonly ConcurrentDictionary<Guid, Channel<string>> _subscribers = new();

        public int SubscriberCount => _subscribers.Count;

        public (Guid Id, ChannelReader<string> Reader) Subscribe()
        {
            var channel = Channel.CreateBounded<string>(new BoundedChannelOptions(100) { FullMode = BoundedChannelFullMode.DropOldest });
            var id = Guid.NewGuid();
            _subscribers[id] = channel;
            return (id, channel.Reader);
        }

        public void Unsubscribe(Guid id)
        {
            if (_subscribers.TryRemove(id, out var channel)) channel.Writer.TryComplete();
        }

        public void Broadcast(string json)
        {
            foreach (var channel in _subscribers.Values) channel.Writer.TryWrite(json);
        }
    }

    // Her geçiş kararını canlı akışa iletir
    public sealed class LiveFeedHandler : IAccessEventHandler
    {
        private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
        private readonly LiveFeed _feed;

        public LiveFeedHandler(LiveFeed feed)
        {
            _feed = feed;
        }

        public Task HandleAsync(AccessDecidedEvent e, CancellationToken cancellationToken)
        {
            var message = new LiveAccessMessage(e.CardUid, e.UserName, e.Granted, e.Reason, e.TimeUtc.UtcDateTime, e.DeviceName);
            _feed.Broadcast(JsonSerializer.Serialize(message, JsonOptions));
            return Task.CompletedTask;
        }
    }

    public static class LiveModule
    {
        public static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(15);

        public static IServiceCollection AddLiveFeature(this IServiceCollection services)
        {
            services.AddSingleton<LiveFeed>();
            services.AddSingleton<IAccessEventHandler, LiveFeedHandler>();
            return services;
        }

        // Server-Sent Events: her geçişte "data: {...}" satırı gönderilir; bağlantı canlı kalsın diye
        // 15 saniyede bir ": ping" yorumu yazılır.
        public static RouteGroupBuilder MapLiveEndpoints(this RouteGroupBuilder api)
        {
            api.MapGet("/live", async (HttpContext http, LiveFeed feed) =>
            {
                var cancellationToken = http.RequestAborted;
                http.Response.Headers.ContentType = "text/event-stream";
                http.Response.Headers.CacheControl = "no-cache";
                http.Response.Headers["X-Accel-Buffering"] = "no";

                var (id, reader) = feed.Subscribe();
                try
                {
                    await http.Response.WriteAsync(": bağlandı\n\n", cancellationToken);
                    await http.Response.Body.FlushAsync(cancellationToken);

                    while (!cancellationToken.IsCancellationRequested)
                    {
                        string line;
                        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                        {
                            timeout.CancelAfter(HeartbeatInterval);
                            try
                            {
                                var json = await reader.ReadAsync(timeout.Token);
                                line = $"data: {json}\n\n";
                            }
                            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                            {
                                line = ": ping\n\n";
                            }
                        }

                        await http.Response.WriteAsync(line, cancellationToken);
                        await http.Response.Body.FlushAsync(cancellationToken);
                    }
                }
                catch (OperationCanceledException)
                {
                    // Tarayıcı bağlantıyı kapattı
                }
                catch (ChannelClosedException)
                {
                    // Abonelik kapatıldı
                }
                finally
                {
                    feed.Unsubscribe(id);
                }
            });

            return api;
        }
    }
}
