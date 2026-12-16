namespace InvoiceOcrNet.Tests;

public class ValidationTests
{
    [Fact]
    public void Scores_cells_and_respects_threshold()
    {
        OcrToken[] input = [new("Invoice No: A1", 0, 0, 10, .95f),
            new("Item", 0, 30, 40, 1), new("Qty", 100, 30, 40, 1), new("Amount", 200, 30, 40, 1),
            new("Sample", 0, 60, 70, .9f), new("1", 100, 60, 70, .6f), new("20", 200, 60, 70, null)];
        var draft = PurchaseInvoiceParser.Parse(input);
        Assert.Contains(new FieldConfidence("invoiceNumber", .95f), draft.Confidence);
        Assert.Contains(draft.Warnings, w => w.Code == "LOW_CONFIDENCE" && w.Field == "quantity" && w.Line == 1);
        Assert.DoesNotContain(draft.Confidence, c => c.Field == "amount");
        Assert.DoesNotContain(PurchaseInvoiceParser.Parse(input, threshold: .6f).Warnings,
            w => w.Code == "LOW_CONFIDENCE");
    }

    [Fact]
    public void Reports_discrepancies_without_overwriting_fields()
    {
        var line = new PurchaseInvoiceLine("Example", "A", "01/25", 2, 100, 10, 150)
            { DiscountPercent = 10, DiscountAmount = 30, IgstAmount = 17 };
        var draft = new PurchaseInvoice("A", new DateOnly(2026, 1, 1), "Supplier", "24ABCDE1234F1Z5",
            150, 20, 170, null, [line], []);
        var result = InvoiceValidation.Check(draft, .75f);
        Assert.True(result.RequiresReview);
        Assert.Equal(line, Assert.Single(result.LineItems));
        foreach (var code in new[] { "GSTIN_CHECKSUM", "EXPIRED", "DISCOUNT_MISMATCH",
            "LINE_AMOUNT", "GST_MISMATCH", "GST_TOTAL" })
            Assert.Contains(result.Warnings, warning => warning.Code == code);
    }
}
