using System.Text.RegularExpressions;

namespace InvoiceOcrNet;

internal static class InvoiceValidation
{
    private const decimal Tolerance = 0.05m;

    internal static PurchaseInvoice Check(PurchaseInvoice invoice, float threshold)
    {
        var warnings = invoice.ReviewReasons.Select(message =>
            new InvoiceWarning("REVIEW", "invoice", message)).ToList();
        foreach (var score in invoice.Confidence.Where(c => c.Score < threshold))
            warnings.Add(new("LOW_CONFIDENCE", score.Field, $"Low OCR confidence for {score.Field}.", score.Line));

        if (invoice.SupplierGstin is string id && !ValidChecksum(id))
            warnings.Add(new("GSTIN_CHECKSUM", "supplierGstin", "Supplier GSTIN checksum failed."));

        var reference = invoice.InvoiceDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
        decimal totalTax = 0;
        bool complete = invoice.LineItems.Count > 0;
        for (int i = 0; i < invoice.LineItems.Count; i++)
        {
            var line = invoice.LineItems[i];
            void Flag(string code, string field, string message) =>
                warnings.Add(new(code, field, $"Line {i + 1}: {message}", i + 1));

            if (line.Expiry is string expiry)
            {
                var match = Regex.Match(expiry.Trim(), @"^(0?[1-9]|1[0-2])[/.-]([0-9]{2}|[0-9]{4})$");
                if (!match.Success)
                    Flag("INVALID_EXPIRY", "expiry", "Verify expiry format.");
                else
                {
                    int year = int.Parse(match.Groups[2].Value);
                    if (match.Groups[2].Length == 2) year += 2000;
                    if (year * 100 + int.Parse(match.Groups[1].Value) < reference.Year * 100 + reference.Month)
                        Flag("EXPIRED", "expiry", "Expiry precedes the reference month.");
                }
            }

            decimal? basis = line.TaxableAmount ?? line.Amount;
            if (line.Quantity is decimal qty && line.UnitRate is decimal rate)
            {
                decimal gross = qty * rate;
                decimal? discount = line.DiscountPercent is >= 0 and <= 100
                    ? gross * (line.DiscountPercent.Value / 100m) : null;
                if (line.DiscountPercent is < 0 or > 100)
                    Flag("DISCOUNT_RANGE", "discountPercent", "Discount percentage outside 0–100.");
                if (line.DiscountAmount is decimal printed && discount is decimal expected &&
                    Math.Abs(printed - expected) > Tolerance)
                    Flag("DISCOUNT_MISMATCH", "discountAmount", "Discount differs from the printed rate.");
                if (basis is decimal net && Math.Abs(gross - (line.DiscountAmount ?? discount ?? 0) - net) > Tolerance)
                    Flag("LINE_AMOUNT", line.TaxableAmount.HasValue ? "taxableAmount" : "amount",
                        "Check quantity, rate and discount against the taxable amount.");
            }

            decimal? components = null;
            if (line.CgstAmount.HasValue || line.SgstAmount.HasValue || line.IgstAmount.HasValue)
                components = (line.CgstAmount ?? 0) + (line.SgstAmount ?? 0) + (line.IgstAmount ?? 0);
            decimal? percent = line.TaxPercent;
            if (percent == null && (line.CgstPercent.HasValue || line.SgstPercent.HasValue || line.IgstPercent.HasValue))
                percent = (line.CgstPercent ?? 0) + (line.SgstPercent ?? 0) + (line.IgstPercent ?? 0);
            decimal? calculated = basis * (percent / 100m);
            if (components is decimal tax && calculated is decimal computed && Math.Abs(tax - computed) > Tolerance)
                Flag("GST_MISMATCH", "taxPercent", "GST components differ from the calculated tax.");
            if ((components ?? calculated) is decimal amount)
                totalTax += Math.Round(amount, 2, MidpointRounding.AwayFromZero);
            else
                complete = false;
        }
        if (complete && invoice.TaxTotal is decimal total && Math.Abs(totalTax - total) > Tolerance)
            warnings.Add(new("GST_TOTAL", "taxTotal", "Line taxes differ from invoice GST."));
        return invoice with
        {
            Warnings = warnings.AsReadOnly(),
            ReviewReasons = warnings.Select(w => w.Message).Distinct().ToArray()
        };
    }

    private static bool ValidChecksum(string id)
    {
        const string alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        if (id.Length != 15) return false;
        int sum = 0;
        for (int i = 0; i < 14; i++)
        {
            int digit = alphabet.IndexOf(id[i]);
            if (digit < 0) return false;
            int product = digit * (1 + i % 2);
            sum += product / 36 + product % 36;
        }
        return id[14] == alphabet[(36 - sum % 36) % 36];
    }
}
