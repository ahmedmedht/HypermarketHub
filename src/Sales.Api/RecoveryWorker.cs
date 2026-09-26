using Sales.Application;

namespace Sales.Api;

public sealed class RecoveryWorker(IServiceScopeFactory scopes, ILogger<RecoveryWorker> logger, TimeProvider clock) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var batch = scopes.CreateScope();
                var ids = await batch.ServiceProvider.GetRequiredService<IOrderStore>().Pending(stoppingToken);
                foreach (var id in ids)
                {
                    try
                    {
                        using var scope = scopes.CreateScope();
                        await scope.ServiceProvider.GetRequiredService<OrderCoordinator>().Process(id, stoppingToken);
                    }
                    catch (Exception error) when (!stoppingToken.IsCancellationRequested)
                    {
                        logger.LogWarning("Order {OrderId} will be retried after {ExceptionType}", id, error.GetType().Name);
                        using var retry = scopes.CreateScope();
                        var store = retry.ServiceProvider.GetRequiredService<IOrderStore>();
                        var order = await store.Find(id, stoppingToken);
                        if (order is not null)
                        {
                            order.RetryLater(clock.GetUtcNow(), Random.Shared.NextDouble());
                            await store.Save(stoppingToken);
                        }
                    }
                }
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Order recovery cycle failed with {ExceptionType}", error.GetType().Name);
            }
        }
    }
}
