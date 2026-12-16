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
    IReadOnlyList<string> ReviewReasons)
{
    public IReadOnlyList<FieldConfidence> Confidence { get; init; } = [];
    public IReadOnlyList<InvoiceWarning> Warnings { get; init; } = [];
    public bool RequiresReview => ReviewReasons.Count > 0 || Warnings.Count > 0;
}

public sealed record FieldConfidence(string Field, float Score, int? Line = null);
public sealed record InvoiceWarning(string Code, string Field, string Message, int? Line = null);

public sealed record PurchaseInvoiceLine(
    string Description,
    string? Batch,
    string? Expiry,
    decimal? Quantity,
    decimal? UnitRate,
    decimal? TaxPercent,
    decimal? Amount)
{
    public string? HsnCode { get; init; }
    public string? Manufacturer { get; init; }
    public string? PackSize { get; init; }
    public decimal? Mrp { get; init; }
    public decimal? FreeQuantity { get; init; }
    public decimal? DiscountPercent { get; init; }
    public decimal? DiscountAmount { get; init; }
    public decimal? TaxableAmount { get; init; }
    public decimal? CgstAmount { get; init; }
    public decimal? SgstAmount { get; init; }
    public decimal? IgstAmount { get; init; }
    public decimal? CgstPercent { get; init; }
    public decimal? SgstPercent { get; init; }
    public decimal? IgstPercent { get; init; }
}
