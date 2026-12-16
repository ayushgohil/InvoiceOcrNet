using System.Diagnostics;

namespace InvoiceOcrNet;

public sealed partial class PurchaseInvoiceReader
{
    /// <summary>Optional PDF page cap. Oversized documents are rejected, never truncated.</summary>
    public int? MaxPdfPages { get; init; }

    /// <summary>Enable local ImageMagick cleanup and orientation retries for scans.</summary>
    public bool EnhanceScans { get; init; }

    public async Task<PurchaseInvoice> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        await using var input = File.OpenRead(path);
        return await ReadAsync(input, cancellationToken);
    }

    public async Task<PurchaseInvoice> ReadAsync(byte[] bytes, CancellationToken cancellationToken = default)
    {
        using var input = new MemoryStream(bytes, writable: false);
        return await ReadAsync(input, cancellationToken);
    }

    /// <summary>Consumes the remaining bytes and leaves the caller's stream open.</summary>
    public async Task<PurchaseInvoice> ReadAsync(Stream input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        cancellationToken.ThrowIfCancellationRequested();
        var dir = Directory.CreateTempSubdirectory("invoiceocr-");
        try
        {
            var signature = new byte[8];
            int count = await input.ReadAtLeastAsync(signature, 8, false, cancellationToken);
            var extension = Identify(signature.AsSpan(0, count));
            var source = Path.Combine(dir.FullName, "input" + extension);
            await using (var file = File.Create(source))
            {
                await file.WriteAsync(signature.AsMemory(0, count), cancellationToken);
                await input.CopyToAsync(file, cancellationToken);
            }

            string[] pages = [source];
            if (extension == ".pdf")
            {
                var prefix = Path.Combine(dir.FullName, "page");
                var arguments = new List<string> { "-png", "-scale-to", "2000" };
                if (MaxPdfPages is int limit)
                {
                    if (limit < 1 || limit == int.MaxValue)
                        throw new ArgumentOutOfRangeException(nameof(MaxPdfPages));
                    // Render one extra page so a partial invoice cannot look complete.
                    arguments.AddRange(["-l", (limit + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)]);
                }
                await RunAsync("pdftoppm", cancellationToken, [.. arguments, source, prefix]);
                pages = Directory.GetFiles(dir.FullName, "page-*.png")
                    .OrderBy(path => int.Parse(Path.GetFileNameWithoutExtension(path)[5..])).ToArray();
                if (pages.Length > MaxPdfPages)
                    throw new InvalidDataException("PDF page limit exceeded.");
                if (pages.Length == 0)
                    throw new InvalidDataException("PDF produced no pages.");
            }

            var drafts = new List<PurchaseInvoice>();
            foreach (var page in pages)
            {
                var candidate = await ScanAsync(page, drafts.Count > 0, page == pages[^1], cancellationToken);
                if (EnhanceScans)
                {
                    var output = Path.Combine(dir.FullName, "clean.png");
                    foreach (var angle in new[] { "0", "90", "180", "270" })
                    {
                        await RunAsync("magick", cancellationToken, page, "-auto-orient", "-background",
                            "white", "-rotate", angle, "-deskew", "40%", "-statistic", "Median", "3x3", output);
                        var clean = await ScanAsync(output, drafts.Count > 0, page == pages[^1], cancellationToken);
                        if (Score(clean).CompareTo(Score(candidate)) > 0)
                            candidate = clean;
                        if (candidate.LineItems.Count > 0 && candidate.ReviewReasons.Count == 0)
                            break;
                    }
                }
                drafts.Add(candidate);
            }
            cancellationToken.ThrowIfCancellationRequested();
            return Combine(drafts, ConfidenceThreshold);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private static (int Fields, int Quality) Score(PurchaseInvoice draft) =>
        ((draft.InvoiceNumber != null ? 1 : 0) + (draft.GrandTotal != null ? 1 : 0) +
         (draft.LineItems.Any(line => line.Quantity != null && line.Amount != null) ? 1 : 0),
         -draft.ReviewReasons.Count);

    private Task<PurchaseInvoice> ScanAsync(string path, bool continuation, bool finalPage, CancellationToken token) =>
        Task.Run(() => ReadPage(path, continuation, finalPage), token);

    internal static string Identify(ReadOnlySpan<byte> header)
    {
        if (header.StartsWith("%PDF-"u8)) return ".pdf";
        if (header.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return ".png";
        if (header.StartsWith(new byte[] { 255, 216, 255 })) return ".jpg";
        throw new InvalidDataException("Expected PDF, PNG or JPEG content.");
    }

    internal static PurchaseInvoice Combine(IReadOnlyList<PurchaseInvoice> pages, float threshold = 0.75f)
    {
        var first = pages[0];
        if (pages.Count == 1) return first;
        var last = pages[^1];
        var lines = pages.SelectMany(p => p.LineItems).ToArray();
        var warnings = pages.SelectMany((p, i) =>
            p.ReviewReasons.Select(reason => $"Page {i + 1}: {reason}")).ToList();
        foreach (var page in pages.Skip(1))
        {
            if ((page.InvoiceNumber != null && page.InvoiceNumber != first.InvoiceNumber) ||
                (page.SupplierGstin != null && page.SupplierGstin != first.SupplierGstin) ||
                (page.InvoiceDate != null && page.InvoiceDate != first.InvoiceDate))
                throw new InvalidDataException("Conflicting invoice details across PDF pages.");
        }
        if (last.Subtotal is decimal subtotal && lines.Length > 0 && lines.All(l => l.Amount.HasValue)
            && Math.Abs(lines.Sum(l => l.Amount!.Value) - subtotal) > 0.05m)
            warnings.Add("Combined line amounts do not match the invoice subtotal.");
        var scores = new List<FieldConfidence>();
        int offset = 0;
        foreach (var page in pages)
        {
            scores.AddRange(page.Confidence.Select(c => c with { Line = c.Line + offset }));
            offset += page.LineItems.Count;
        }
        return InvoiceValidation.Check(first with
        {
            LineItems = lines, ReviewReasons = warnings.AsReadOnly(), Subtotal = last.Subtotal,
            TaxTotal = last.TaxTotal, GrandTotal = last.GrandTotal, RoundOff = last.RoundOff,
            Confidence = scores.AsReadOnly()
        }, threshold);
    }

    private static async Task RunAsync(string tool, CancellationToken token, params string[] args)
    {
        token.ThrowIfCancellationRequested();
        var info = new ProcessStartInfo(tool) { UseShellExecute = false, RedirectStandardError = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = new Process { StartInfo = info };
        try { process.Start(); }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new InvalidOperationException($"Install {tool} and make it available on PATH.", ex);
        }
        var errors = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync(token); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            throw;
        }
        var message = await errors;
        if (process.ExitCode != 0)
            throw new InvalidDataException($"{tool} failed. {message.Trim()}");
    }
}
