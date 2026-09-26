using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

// A bounded, read-only local performance probe, not a production capacity test.
var endpoint = new Uri(args.ElementAtOrDefault(0) ?? "http://127.0.0.1:5102/api/v1/products/");
if (!endpoint.IsLoopback || endpoint.Scheme is not ("http" or "https") || endpoint.AbsolutePath != "/api/v1/products/")
    throw new ArgumentException("Only the loopback products-list endpoint is allowed.");
var requests = int.Parse(args.ElementAtOrDefault(1) ?? "50");
var concurrency = int.Parse(args.ElementAtOrDefault(2) ?? "2");
if (requests is < 1 or > 150 || concurrency is < 1 or > 5)
    throw new ArgumentException("Use 1-150 requests and 1-5 concurrent workers.");
var token = Environment.GetEnvironmentVariable("LOAD_ACCESS_TOKEN") ?? throw new InvalidOperationException("Set LOAD_ACCESS_TOKEN to a current local JWT. Never pass it as a command-line argument.");
using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
using var warmup = await http.GetAsync(endpoint);
warmup.EnsureSuccessStatusCode();
var timings = new ConcurrentBag<double>();
var statuses = new ConcurrentDictionary<string, int>();
var duration = Stopwatch.StartNew();
await Parallel.ForEachAsync(Enumerable.Range(0, requests), new ParallelOptions { MaxDegreeOfParallelism = concurrency }, async (_, ct) =>
{
    var watch = Stopwatch.StartNew();
    string status;
    try
    { using var response = await http.GetAsync(endpoint, ct); status = ((int)response.StatusCode).ToString(); }
    catch (Exception error) when (error is HttpRequestException or TaskCanceledException) { status = error.GetType().Name; }
    timings.Add(watch.Elapsed.TotalMilliseconds);
    statuses.AddOrUpdate(status, 1, (_, count) => count + 1);
});
duration.Stop();
var sorted = timings.Order().ToArray();
double Percentile(double fraction) => sorted[Math.Clamp((int)Math.Ceiling(sorted.Length * fraction) - 1, 0, sorted.Length - 1)];
Console.WriteLine(JsonSerializer.Serialize(new
{
    requests,
    concurrency,
    elapsedSeconds = duration.Elapsed.TotalSeconds,
    requestsPerSecond = requests / duration.Elapsed.TotalSeconds,
    p50Milliseconds = Percentile(.50),
    p95Milliseconds = Percentile(.95),
    maxMilliseconds = sorted[^1],
    statuses,
    limitation = "Local read-only warm-process sample; not an SLA or a stress/soak assessment."
}, new JsonSerializerOptions { WriteIndented = true }));
return statuses.Keys.All(x => x == ((int)HttpStatusCode.OK).ToString()) ? 0 : 1;
