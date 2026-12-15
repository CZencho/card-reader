using System.Threading.Channels;

namespace CardReaderAPI.Features.Access.Events
{
    // Her kart okutmadan sonra yayınlanan olay
    public sealed record AccessDecidedEvent(
        string CardUid,
        string? UserName,
        bool Granted,
        string Reason,
        DateTimeOffset TimeUtc,
        string? DeviceName = null);

    // Olaya tepki vermek isteyen modüller bu arayüzü uygular ve
    // AddSingleton<IAccessEventHandler, ...>() ile kaydeder (ör. Telegram bildirimi).
    public interface IAccessEventHandler
    {
        Task HandleAsync(AccessDecidedEvent accessEvent, CancellationToken cancellationToken);
    }

    // Olaylar bu kuyruğa yazılır; ESP32'ye cevap, dinleyicilerin bitmesini beklemeden döner.
    public sealed class AccessEventQueue
    {
        private readonly Channel<AccessDecidedEvent> _channel = Channel.CreateBounded<AccessDecidedEvent>(
            new BoundedChannelOptions(1000) { FullMode = BoundedChannelFullMode.DropOldest });

        public void Publish(AccessDecidedEvent accessEvent) => _channel.Writer.TryWrite(accessEvent);

        public IAsyncEnumerable<AccessDecidedEvent> ReadAllAsync(CancellationToken cancellationToken) =>
            _channel.Reader.ReadAllAsync(cancellationToken);
    }

    // Kuyruktaki olayları sırayla tüm dinleyicilere iletir. Bir dinleyicinin hatası diğerlerini etkilemez.
    public sealed class AccessEventDispatcher : BackgroundService
    {
        private readonly AccessEventQueue _queue;
        private readonly IEnumerable<IAccessEventHandler> _handlers;
        private readonly ILogger<AccessEventDispatcher> _logger;

        public AccessEventDispatcher(
            AccessEventQueue queue,
            IEnumerable<IAccessEventHandler> handlers,
            ILogger<AccessEventDispatcher> logger)
        {
            _queue = queue;
            _handlers = handlers;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                await foreach (var accessEvent in _queue.ReadAllAsync(stoppingToken))
                {
                    foreach (var handler in _handlers)
                    {
                        try
                        {
                            await handler.HandleAsync(accessEvent, stoppingToken);
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            _logger.LogError(ex, "Olay dinleyicisi hata verdi: {Handler}", handler.GetType().Name);
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Uygulama kapanıyor
            }
        }
    }
}
