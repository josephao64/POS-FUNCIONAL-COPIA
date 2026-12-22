using System.Threading.RateLimiting;

namespace ControlOperativo.Web.Services;

public sealed class ColaEscrituras : IAsyncDisposable
{
    private readonly PartitionedRateLimiter<string> limiter = PartitionedRateLimiter.Create<string, string>(
        key => RateLimitPartition.GetConcurrencyLimiter(key, _ => new ConcurrencyLimiterOptions
        {
            PermitLimit = 1,
            QueueLimit = 64,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst
        }));

    public ValueTask<RateLimitLease> EsperarVentaAsync(string sucursalId, CancellationToken ct) =>
        limiter.AcquireAsync($"pos:{sucursalId}", cancellationToken: ct);

    public ValueTask<RateLimitLease> EsperarEntradaBodegaAsync(CancellationToken ct) =>
        limiter.AcquireAsync("bodega:entrada", cancellationToken: ct);

    public ValueTask DisposeAsync() => limiter.DisposeAsync();
}
