using InvoiceOcrNet;

if (args.Length is < 1 or > 2)
    throw new ArgumentException("Pass the path to the synthetic pharmacy invoice PNG.");

using var reader = new PurchaseInvoiceReader();
var invoice = reader.ReadImage(args[0]);

Expect("Invoice number", "INV-1048", invoice.InvoiceNumber);
Expect("Invoice date", new DateOnly(2026, 11, 18), invoice.InvoiceDate);
Expect("Supplier", "Example Pharma Supply", invoice.SupplierName);
Expect("Supplier GSTIN", "24ABCDE1234F1Z5", invoice.SupplierGstin);
Expect("Subtotal", 1250m, invoice.Subtotal);
Expect("Tax total", 150m, invoice.TaxTotal);
Expect("Grand total", 1400m, invoice.GrandTotal);
Expect("Number of line items", 2, invoice.LineItems.Count);
Expect("First line", new PurchaseInvoiceLine("Paracetamol 500 mg", "PX104", "08/2028", 20, 25, 12, 500),
    invoice.LineItems[0]);
Expect("Second line", new PurchaseInvoiceLine("Digital Thermometer", "DT201", "09/2028", 10, 75, 12, 750),
    invoice.LineItems[1]);

Expect("Review reasons", 1, invoice.ReviewReasons.Count);
Expect("Synthetic GSTIN checksum", "GSTIN_CHECKSUM", invoice.Warnings.Single().Code);

// Parser-only cases live in tests/InvoiceOcrNet.Tests (run with `dotnet test`).
Console.WriteLine("Synthetic invoice OCR extraction check passed.");

static void Expect<T>(string field, T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new InvalidOperationException($"{field}: expected '{expected}', got '{actual}'.");
}

await using var stream = File.OpenRead(args[0]);
var streamed = await reader.ReadAsync(stream);
Expect("Stream number", invoice.InvoiceNumber, streamed.InvoiceNumber);
Expect("Stream left open", true, stream.CanRead);
var fromBytes = await reader.ReadAsync(await File.ReadAllBytesAsync(args[0]));
Expect("Byte array total", invoice.GrandTotal, fromBytes.GrandTotal);
using var cancellation = new CancellationTokenSource();
cancellation.Cancel();
try
{
    await reader.ReadAsync(stream, cancellation.Token);
    throw new InvalidOperationException("Expected cancellation.");
}
catch (OperationCanceledException) { }

if (args.Length == 2)
{
    var repeated = await reader.ReadAsync(args[1]);
    Expect("Two PDF pages", 4, repeated.LineItems.Count);
    Expect("Second page scores", true, repeated.Confidence.Any(c => c.Line == 4));
    Expect("Repeated page subtotal warning", true, repeated.ReviewReasons.Any(r => r.StartsWith("Combined")));
    using var enhanced = new PurchaseInvoiceReader { EnhanceScans = true };
    var cleaned = await enhanced.ReadAsync(args[0]);
    Expect("Enhanced scan", invoice.InvoiceNumber, cleaned.InvoiceNumber);
}
