using InvoiceOcrNet;

if (args.Length != 1)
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

Expect("Review reasons", 0, invoice.ReviewReasons.Count);

var ambiguous = PurchaseInvoiceParser.Parse([
    At("Invoice No: INV-1048", 0, 10),
    At("Invoice No: INV-1049", 0, 30),
    At("Date: 04/12/2026", 0, 50),
    At("Due Date: 04/01/2027", 0, 70),
    At("Bill To: Demo Hospital GSTIN: 27ABCDE1234F1Z5", 0, 90),
    At("Item", 0, 110), At("Qty", 100, 110), At("Amount", 200, 110),
    At("Sample item", 0, 130), At("1", 100, 130), At("10,00", 200, 130),
    At("Subtotal 10.00", 0, 150), At("Total GST 1.00", 0, 170), At("Grand Total 15.00", 0, 190)
]);
Expect<string?>("Conflicting invoice numbers", null, ambiguous.InvoiceNumber);
Expect("Day-first invoice date", new DateOnly(2026, 12, 4), ambiguous.InvoiceDate);
Expect<string?>("Buyer GSTIN excluded", null, ambiguous.SupplierGstin);
Expect<decimal?>("Malformed amount excluded", null, ambiguous.LineItems.Single().Amount);
Expect("Grand total mismatch flagged", true,
    ambiguous.ReviewReasons.Any(reason => reason.StartsWith("Subtotal plus tax")));

Console.WriteLine("Synthetic invoice extraction and parser checks passed.");

static OcrToken At(string text, int x, int y) => new(text, x, y, y + 10, 0.99f);

static void Expect<T>(string field, T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new InvalidOperationException($"{field}: expected '{expected}', got '{actual}'.");
}
