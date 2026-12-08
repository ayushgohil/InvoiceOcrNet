namespace InvoiceOcrNet.Tests;

public class PurchaseInvoiceParserTests
{
    private static OcrToken At(string text, int x, int y, int? right = null) =>
        new(text, x, y, y + 10, 0.99f, right);

    [Fact]
    public void Parses_labeled_invoice_with_line_items_and_totals()
    {
        var invoice = PurchaseInvoiceParser.Parse([
            At("Supplier: Example Pharma Supply", 0, 10),
            At("Supplier GSTIN: 24ABCDE1234F1Z5", 0, 30),
            At("Invoice No: INV-1048", 0, 50),
            At("Invoice Date: 18/11/2026", 0, 70),
            At("Bill To: Demo Hospital", 0, 90),
            At("Item", 0, 120), At("Batch", 200, 120), At("Expiry", 300, 120), At("Qty", 400, 120),
            At("Rate", 500, 120), At("GST%", 600, 120), At("Amount", 700, 120),
            At("Paracetamol 500 mg", 0, 150), At("PX104", 200, 150), At("08/2028", 300, 150),
            At("20", 400, 150), At("25.00", 500, 150), At("12%", 600, 150), At("500.00", 700, 150),
            At("Digital Thermometer", 0, 180), At("DT201", 200, 180), At("09/2028", 300, 180),
            At("10", 400, 180), At("75.00", 500, 180), At("12%", 600, 180), At("750.00", 700, 180),
            At("Subtotal", 500, 220), At("1,250.00", 700, 220),
            At("Total GST", 500, 250), At("150.00", 700, 250),
            At("Grand Total", 500, 280), At("1,400.00", 700, 280)
        ]);

        Assert.Equal("INV-1048", invoice.InvoiceNumber);
        Assert.Equal(new DateOnly(2026, 11, 18), invoice.InvoiceDate);
        Assert.Equal("Example Pharma Supply", invoice.SupplierName);
        Assert.Equal("24ABCDE1234F1Z5", invoice.SupplierGstin);
        Assert.Equal(1250m, invoice.Subtotal);
        Assert.Equal(150m, invoice.TaxTotal);
        Assert.Equal(1400m, invoice.GrandTotal);
        Assert.Null(invoice.RoundOff);
        Assert.Equal(2, invoice.LineItems.Count);
        Assert.Equal(new PurchaseInvoiceLine("Paracetamol 500 mg", "PX104", "08/2028", 20, 25, 12, 500),
            invoice.LineItems[0]);
        Assert.Equal(new PurchaseInvoiceLine("Digital Thermometer", "DT201", "09/2028", 10, 75, 12, 750),
            invoice.LineItems[1]);
        Assert.Empty(invoice.ReviewReasons);
    }

    [Fact]
    public void Assigns_right_aligned_numbers_to_the_column_they_end_in()
    {
        // Values start left of their header but end at the header's right edge.
        var invoice = PurchaseInvoiceParser.Parse([
            At("Item", 0, 100, 40), At("Qty", 400, 100, 430), At("Rate", 500, 100, 540),
            At("Amount", 700, 100, 760),
            At("Syringe", 0, 130, 60), At("1,000", 385, 130, 430), At("125.50", 490, 130, 540),
            At("1,25,500.00", 650, 130, 760)
        ]);

        var line = Assert.Single(invoice.LineItems);
        Assert.Equal("Syringe", line.Description);
        Assert.Equal(1000m, line.Quantity);
        Assert.Equal(125.5m, line.UnitRate);
        Assert.Equal(125500m, line.Amount);
    }

    [Fact]
    public void Unrecognized_pharma_columns_do_not_leak_into_neighbouring_cells()
    {
        var invoice = PurchaseInvoiceParser.Parse([
            At("Item", 0, 100), At("Pack", 150, 100), At("Batch", 250, 100), At("Qty", 350, 100),
            At("Rate", 450, 100), At("Amount", 550, 100),
            At("Cetirizine", 0, 130), At("10x10", 150, 130), At("B77", 250, 130), At("5", 350, 130),
            At("10.00", 450, 130), At("50.00", 550, 130)
        ]);

        var line = Assert.Single(invoice.LineItems);
        Assert.Equal("Cetirizine", line.Description);
        Assert.Equal("B77", line.Batch);
        Assert.Equal(5m, line.Quantity);
        Assert.Equal(10m, line.UnitRate);
        Assert.Equal(50m, line.Amount);
    }

    [Fact]
    public void Sums_cgst_and_sgst_rows_that_include_rates_across_slabs()
    {
        var invoice = PurchaseInvoiceParser.Parse([
            At("Item", 0, 100), At("Qty", 400, 100), At("Amount", 700, 100),
            At("Item A", 0, 130), At("1", 400, 130), At("1,000.00", 700, 130),
            At("Subtotal", 500, 170), At("1,000.00", 700, 170),
            At("CGST 2.5%", 500, 200), At("25.00", 700, 200),
            At("SGST 2.5%", 500, 230), At("25.00", 700, 230),
            At("CGST 6%", 500, 260), At("60.00", 700, 260),
            At("SGST 6%", 500, 290), At("60.00", 700, 290),
            At("Grand Total", 500, 320), At("1,170.00", 700, 320)
        ]);

        Assert.Equal(1000m, invoice.Subtotal);
        Assert.Equal(170m, invoice.TaxTotal);
        Assert.Equal(1170m, invoice.GrandTotal);
        Assert.DoesNotContain(invoice.ReviewReasons,
            reason => reason.StartsWith("Subtotal plus tax") || reason.StartsWith("Invoice totals"));
    }

    [Fact]
    public void Reads_round_off_and_does_not_flag_a_total_it_explains()
    {
        var invoice = PurchaseInvoiceParser.Parse([
            At("Subtotal 1,000.00", 0, 10),
            At("Total GST 120.40", 0, 30),
            At("Round off -0.40", 0, 50),
            At("Grand Total 1,120.00", 0, 70)
        ]);

        Assert.Equal(-0.40m, invoice.RoundOff);
        Assert.Equal(120.40m, invoice.TaxTotal);
        Assert.Equal(1120m, invoice.GrandTotal);
        Assert.DoesNotContain(invoice.ReviewReasons, reason => reason.StartsWith("Subtotal plus tax"));
    }

    [Fact]
    public void Still_flags_a_total_that_round_off_does_not_explain()
    {
        var invoice = PurchaseInvoiceParser.Parse([
            At("Subtotal 1,000.00", 0, 10),
            At("Total GST 120.00", 0, 30),
            At("Round off 0.40", 0, 50),
            At("Grand Total 1,130.00", 0, 70)
        ]);

        Assert.Contains(invoice.ReviewReasons, reason => reason.StartsWith("Subtotal plus tax"));
    }

    [Fact]
    public void Reads_bill_number_and_bill_date_labels()
    {
        var invoice = PurchaseInvoiceParser.Parse([
            At("Bill No: B-77", 0, 10),
            At("Bill Date: 05/12/2026", 0, 30)
        ]);

        Assert.Equal("B-77", invoice.InvoiceNumber);
        Assert.Equal(new DateOnly(2026, 12, 5), invoice.InvoiceDate);
    }

    [Fact]
    public void Reads_tax_percent_with_a_space_before_the_percent_sign()
    {
        var invoice = PurchaseInvoiceParser.Parse([
            At("Item", 0, 100), At("Qty", 200, 100), At("GST%", 300, 100), At("Amount", 400, 100),
            At("Gauze", 0, 130), At("2", 200, 130), At("12 %", 300, 130), At("10.00", 400, 130)
        ]);

        Assert.Equal(12m, Assert.Single(invoice.LineItems).TaxPercent);
    }

    [Fact]
    public void Ambiguous_or_malformed_values_are_left_null_and_flagged()
    {
        var invoice = PurchaseInvoiceParser.Parse([
            At("Invoice No: INV-1048", 0, 10),
            At("Invoice No: INV-1049", 0, 30),
            At("Date: 04/12/2026", 0, 50),
            At("Due Date: 04/01/2027", 0, 70),
            At("Bill To: Demo Hospital GSTIN: 27ABCDE1234F1Z5", 0, 90),
            At("Item", 0, 110), At("Qty", 100, 110), At("Amount", 200, 110),
            At("Sample item", 0, 130), At("1", 100, 130), At("10,00", 200, 130),
            At("Subtotal 10.00", 0, 150), At("Total GST 1.00", 0, 170), At("Grand Total 15.00", 0, 190)
        ]);

        Assert.Null(invoice.InvoiceNumber);
        Assert.Equal(new DateOnly(2026, 12, 4), invoice.InvoiceDate);
        Assert.Null(invoice.SupplierGstin);
        Assert.Null(Assert.Single(invoice.LineItems).Amount);
        Assert.Contains(invoice.ReviewReasons, reason => reason.StartsWith("Subtotal plus tax"));
    }
}
