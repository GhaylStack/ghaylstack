using System.Diagnostics;
using System.Text;
using GhaylStack.Modules.Reporting.Contracts;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;

namespace GhaylStack.Modules.Reporting.Rendering;

public sealed class PrintReportRenderer : IReportRenderer
{
    public string Format => "print";
    public string MediaType => "text/html; charset=utf-8";
    public Task<byte[]> RenderAsync(ReportDocument document, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Task.FromResult(Encoding.UTF8.GetBytes(ReportContent.Html(document, cancellationToken)));
    }
}

public sealed partial class PdfReportRenderer(IOptions<ReportingOptions> options, ILogger<PdfReportRenderer> logger, ReportCapacity capacity) : IReportRenderer, IHtmlPdfPrinter
{
    public string Format => "pdf";
    public string MediaType => "application/pdf";

    public async Task<byte[]> RenderAsync(ReportDocument document, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        var html = ReportContent.Html(document, cancellationToken);
        return await PrintCoreAsync(html, false, cancellationToken).ConfigureAwait(false);
    }

    public async Task<byte[]> PrintAsync(string html, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(html);
        if (!await capacity.Slots.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            throw ReportService.Error("busy", System.Net.HttpStatusCode.TooManyRequests);
        using var time = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        time.CancelAfter(TimeSpan.FromSeconds(options.Value.TimeoutSeconds));
        try
        {
            var bytes = await PrintCoreAsync(html, true, time.Token).ConfigureAwait(false);
            time.Token.ThrowIfCancellationRequested();
            if (bytes.Length > options.Value.MaxFileBytes) throw new ReportLimitException();
            return bytes;
        }
        catch (ReportLimitException) { throw ReportService.Error("large", System.Net.HttpStatusCode.RequestEntityTooLarge); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw ReportService.Error("timeout", System.Net.HttpStatusCode.RequestTimeout);
        }
        finally { capacity.Slots.Release(); }
    }

    private async Task<byte[]> PrintCoreAsync(string html, bool addFonts, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var playwright = await Playwright.CreateAsync().ConfigureAwait(false);
        await using var browser = await playwright.Chromium.LaunchAsync(new()
        {
            Channel = "chromium",
            ChromiumSandbox = true,
            Timeout = options.Value.TimeoutSeconds * 1000
        }).ConfigureAwait(false);
        await using var context = await browser.NewContextAsync(new()
        {
            JavaScriptEnabled = false,
            Offline = true,
            ServiceWorkers = ServiceWorkerPolicy.Block,
            AcceptDownloads = false
        }).ConfigureAwait(false);
        await context.RouteAsync("**/*", route => route.AbortAsync()).ConfigureAwait(false);
        var page = await context.NewPageAsync().ConfigureAwait(false);
        var session = await browser.NewBrowserCDPSessionAsync().ConfigureAwait(false);
        using var monitor = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var memory = MonitorAsync(session, options.Value.MemoryMiB, monitor.Token);
        var print = PrintPageAsync(page, html, addFonts);
        try
        {
            var finished = await Task.WhenAny(print, memory).WaitAsync(cancellationToken).ConfigureAwait(false);
            if (finished == memory) await memory.ConfigureAwait(false);
            return await print.ConfigureAwait(false);
        }
        finally
        {
            await monitor.CancelAsync().ConfigureAwait(false);
            await browser.CloseAsync().ConfigureAwait(false);
            try { await memory.ConfigureAwait(false); }
            catch (OperationCanceledException) when (monitor.IsCancellationRequested) { /* The render finished, so its memory monitor was stopped. */ }
        }
    }

    private static async Task<byte[]> PrintPageAsync(IPage page, string html, bool addFonts)
    {
        if (addFonts) html = html.Replace("</head>", "<style>" + ReportContent.FontCss.Value + "</style></head>", StringComparison.OrdinalIgnoreCase);
        await page.SetContentAsync(html, new() { WaitUntil = WaitUntilState.Load }).ConfigureAwait(false);

        // This fixed expression only waits for embedded fonts and never interpolates report data.
        await page.EvaluateAsync("document.fonts.ready.then(() => true)").ConfigureAwait(false);
        return await page.PdfAsync(new() { Format = "A4", PreferCSSPageSize = true, PrintBackground = true }).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Report Chromium sampled peak {PeakBytes} bytes (limit {LimitMiB} MiB)")]
    private static partial void LogPeak(ILogger logger, long peakBytes, int limitMiB);

    private async Task MonitorAsync(ICDPSession session, int maxMiB, CancellationToken ct)
    {
        long peak = 0;
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var info = await session.SendAsync("SystemInfo.getProcessInfo").ConfigureAwait(false);
                long bytes = 0;
                if (info.HasValue)
                {
                    foreach (var entry in info.Value.GetProperty("processInfo").EnumerateArray())
                    {
                        try
                        {
                            using var process = Process.GetProcessById(entry.GetProperty("id").GetInt32());
                            bytes += process.WorkingSet64;
                        }
                        catch (ArgumentException) { /* A Chromium worker exited after enumeration. */ }
                    }
                }
                peak = Math.Max(peak, bytes);
                if (bytes > maxMiB * 1024L * 1024L) throw new ReportLimitException();
                await Task.Delay(150, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            LogPeak(logger, peak, maxMiB);
        }
    }
}