using BuildingBlocks.Core;
namespace Sales.Domain;

public static class RetrySchedule
{
    public static DateTimeOffset Next(int attempt, DateTimeOffset now, double jitter)
    {
        Guard.Against(attempt < 1 || !double.IsFinite(jitter) || jitter is < 0 or >= 1, "Invalid retry schedule inputs.");
        var seconds = Math.Min(60, 2 * Math.Pow(2, Math.Min(attempt, 5)));
        // Equal jitter remains inside the 60-second cap even during long outages.
        return now.AddSeconds(seconds / 2 + seconds / 2 * jitter);
    }
}
