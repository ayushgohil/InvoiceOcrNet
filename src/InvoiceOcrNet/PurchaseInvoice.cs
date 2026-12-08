namespace InvoiceOcrNet;

public sealed record PurchaseInvoice(
    string? InvoiceNumber,
    DateOnly? InvoiceDate,
    string? SupplierName,
    string? SupplierGstin,
    decimal? Subtotal,
    decimal? TaxTotal,
    decimal? GrandTotal,
    decimal? RoundOff,
    IReadOnlyList<PurchaseInvoiceLine> LineItems,
    IReadOnlyList<string> ReviewReasons);

public sealed record PurchaseInvoiceLine(
    string Description,
    string? Batch,
    string? Expiry,
    decimal? Quantity,
    decimal? UnitRate,
    decimal? TaxPercent,
    decimal? Amount);
