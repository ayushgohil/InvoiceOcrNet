namespace InvoiceOcrNet.Tests;

public class DocumentTests
{
    [Fact]
    public void Detects_content_without_a_filename()
    {
        Assert.Equal(".pdf", PurchaseInvoiceReader.Identify("%PDF-1.4"u8));
        Assert.Equal(".jpg", PurchaseInvoiceReader.Identify([255, 216, 255]));
        Assert.Throws<InvalidDataException>(() => PurchaseInvoiceReader.Identify("unknown"u8));
    }

    [Theory]
    [InlineData("Product Name", "Qty", "Rate", "Amount")]
    [InlineData("Description", "Quantity", "Unit Price", "Net Amount")]
    public void Combines_repeated_headers_and_checks_document_totals(string item, string qty, string rate, string amount)
    {
        static OcrToken At(string text, int x, int y) => new(text, x, y, y + 10, 1f);
        OcrToken[] Table(string name) => [
            At(item, 0, 40), At(qty, 100, 40), At(rate, 200, 40), At(amount, 300, 40),
            At(name, 0, 70), At("2", 100, 70), At("5", 200, 70), At("10", 300, 70)];
        var first = PurchaseInvoiceParser.Parse([At("Bill No: A1", 0, 10), .. Table("First")], finalPage: false);
        var last = PurchaseInvoiceParser.Parse([.. Table("Second"), At("Subtotal 20", 0, 100),
            At("Total GST 2", 0, 130), At("Grand Total 22", 0, 160)], continuation: true);
        var result = PurchaseInvoiceReader.Combine([first, last]);
        Assert.Equal("A1", result.InvoiceNumber);
        Assert.Equal("First", result.LineItems[0].Description);
        Assert.Equal("Second", result.LineItems[1].Description);
        Assert.Equal(22m, result.GrandTotal);
        Assert.DoesNotContain(result.ReviewReasons, r => r.Contains("subtotal") || r.Contains("totals"));
        Assert.Contains(PurchaseInvoiceReader.Combine([first, last with { Subtotal = 21 }]).ReviewReasons,
            r => r.Contains("Combined"));
        Assert.Throws<InvalidDataException>(() =>
            PurchaseInvoiceReader.Combine([first, last with { InvoiceNumber = "B2" }]));
    }
}
