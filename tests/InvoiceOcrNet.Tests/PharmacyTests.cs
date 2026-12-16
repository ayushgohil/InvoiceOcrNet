namespace InvoiceOcrNet.Tests;

public class PharmacyTests
{
    private static OcrToken Word(string value, int x, int y) => new(value, x, y, y + 10, 1f);

    [Fact]
    public void Reads_pharmacy_columns_and_keeps_tax_rates_separate()
    {
        string[] headers = ["Item", "HSN", "Mfg", "Pack", "Qty", "Free Qty", "MRP", "Disc%",
            "Disc Amt", "Taxable Value", "CGST%", "CGST", "SGST", "IGST", "Amount"];
        string[] values = ["Sample", "0123", "Example", "10x10", "2", "1", "100", "10%",
            "20", "180", "5%", "9", "9", "0", "198"];
        var invoice = PurchaseInvoiceParser.Parse(headers.Select((h, i) => Word(h, i * 100, 10))
            .Concat(values.Select((v, i) => Word(v, i * 100, 40))));
        var line = Assert.Single(invoice.LineItems);
        Assert.Equal("0123", line.HsnCode);
        Assert.Equal("Example", line.Manufacturer);
        Assert.Equal("10x10", line.PackSize);
        Assert.Equal(100m, line.Mrp);
        Assert.Equal(1m, line.FreeQuantity);
        Assert.Equal(10m, line.DiscountPercent);
        Assert.Equal(20m, line.DiscountAmount);
        Assert.Equal(180m, line.TaxableAmount);
        Assert.Equal(5m, line.CgstPercent);
        Assert.Equal(9m, line.CgstAmount);
        Assert.Equal(9m, line.SgstAmount);
        Assert.Equal(0m, line.IgstAmount);
        Assert.Contains(invoice.ReviewReasons, reason => reason.Contains("batch"));
        Assert.Contains(invoice.ReviewReasons, reason => reason.Contains("expiry"));
    }

    [Fact]
    public void Reads_split_header_and_flags_wrapped_description()
    {
        var invoice = PurchaseInvoiceParser.Parse([
            Word("Date: 5/12/26", 0, 0), Word("Item", 0, 20),
            Word("Qty", 100, 35), Word("Disc", 200, 35), Word("Amount", 300, 35),
            Word("Sample", 0, 60), Word("1", 100, 60), Word("5", 200, 60), Word("10", 300, 60),
            Word("tablets", 0, 75)]);
        Assert.Equal(new DateOnly(2026, 12, 5), invoice.InvoiceDate);
        var line = Assert.Single(invoice.LineItems);
        Assert.Equal("Sample tablets", line.Description);
        Assert.Null(line.DiscountAmount);
        Assert.Null(line.DiscountPercent);
        Assert.Contains(invoice.ReviewReasons, reason => reason.Contains("wrapped"));
    }

    [Theory]
    [InlineData("+0.40", true)]
    [InlineData("-0.40", false)]
    [InlineData("0.40", false)]
    public void Respects_explicit_rounding_signs(string adjustment, bool mismatch)
    {
        var invoice = PurchaseInvoiceParser.Parse([
            Word("Subtotal 100", 0, 0), Word("Total GST 12.40", 0, 20),
            Word("Round off " + adjustment, 0, 40), Word("Grand Total 112", 0, 60)]);
        Assert.Equal(mismatch, invoice.ReviewReasons.Any(reason => reason.StartsWith("Subtotal plus tax")));
    }
}
