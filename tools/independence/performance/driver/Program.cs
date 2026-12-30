using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Text.Json;

if (args.Length != 2 || !int.TryParse(args[0], out int warmup) || !int.TryParse(args[1], out int samples)
    || warmup is < 2 or > 2000 || samples is < 2 or > 10000 || (warmup | samples) % 2 != 0)
    throw new ArgumentException("Expected even warmup and sample counts.");

await using var app = await Fixture.StartAsync();
using var suite = new Workloads(app, await Fixture.SeedAsync(app.Services));
await suite.InitializeAsync();
var rows = new List<object>();
foreach (var workload in suite.Cases)
{
    for (int i = 0; i < warmup * workload.Batch; i++)
        await workload.Execute(i);
    await suite.VerifyAsync();

    using var process = Process.GetCurrentProcess();
    var durations = new long[samples];
    var liveStart = GC.GetTotalMemory(forceFullCollection: true);
    var rssStart = process.WorkingSet64;
    int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
    var allocated = GC.GetTotalAllocatedBytes(precise: true);
    var begin = Stopwatch.GetTimestamp();
    for (int s = 0; s < samples; s++)
    {
        long start = Stopwatch.GetTimestamp();
        for (int j = 0; j < workload.Batch; j++)
            await workload.Execute(s * workload.Batch + j);
        durations[s] = Stopwatch.GetTimestamp() - start;
    }
    var elapsed = Stopwatch.GetTimestamp() - begin;
    allocated = GC.GetTotalAllocatedBytes(precise: true) - allocated;
    var collections = new[] { GC.CollectionCount(0) - gen0, GC.CollectionCount(1) - gen1, GC.CollectionCount(2) - gen2 };
    process.Refresh();
    var rssEnd = process.WorkingSet64;
    var peakRss = process.PeakWorkingSet64;
    var liveEnd = GC.GetTotalMemory(forceFullCollection: true);
    await suite.VerifyAsync();

    Array.Sort(durations);
    double Percentile(int p) => durations[(samples * p + 99) / 100 - 1]
        * 1e6 / Stopwatch.Frequency / workload.Batch;
    int operations = samples * workload.Batch;
    rows.Add(new
    {
        name = workload.Name, batch = workload.Batch, operations, elapsed_ticks = elapsed,
        p50_us = Percentile(50), p95_us = Percentile(95), p99_us = Percentile(99),
        ops_s = operations * (double)Stopwatch.Frequency / elapsed,
        allocated_bytes = allocated, alloc_B_op = (double)allocated / operations,
        live_start_B = liveStart, live_end_B = liveEnd, rss_start_B = rssStart, rss_end_B = rssEnd,
        process_peak_B = peakRss, collections
    });
}
Console.WriteLine(JsonSerializer.Serialize(new
{
    framework = RuntimeInformation.FrameworkDescription,
    arch = RuntimeInformation.ProcessArchitecture.ToString(),
    processors = Environment.ProcessorCount,
    server_gc = GCSettings.IsServerGC,
    frequency = Stopwatch.Frequency,
    warmup, samples, catalog_size = suite.CatalogSize, bodies_sha256 = suite.BodyHash, rows
}));
