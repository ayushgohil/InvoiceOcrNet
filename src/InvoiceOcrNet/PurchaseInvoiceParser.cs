using System.Globalization;
using System.Text.RegularExpressions;

namespace InvoiceOcrNet;

internal readonly record struct OcrToken(string Text, int X, int Top, int Bottom, float? Score, int? Right = null)
{
    public double Middle => (Top + (double)Bottom) / 2;
    public int Height => Math.Max(1, Bottom - Top);
}

internal static partial class PurchaseInvoiceParser
{
    private const float LowConfidence = 0.75f;

    private static readonly Dictionary<string, string> ColumnNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["item"] = "description", ["itemname"] = "description", ["description"] = "description",
        ["product"] = "description", ["productname"] = "description",
        ["batch"] = "batch", ["batchno"] = "batch", ["batchnumber"] = "batch",
        ["exp"] = "expiry", ["expiry"] = "expiry", ["expdate"] = "expiry", ["expirydate"] = "expiry",
        ["qty"] = "quantity", ["quantity"] = "quantity",
        ["rate"] = "rate", ["unitrate"] = "rate", ["unitprice"] = "rate",
        ["gst"] = "tax", ["gst%"] = "tax", ["tax%"] = "tax",
        ["amount"] = "amount", ["lineamount"] = "amount", ["netamount"] = "amount",
        ["sr"] = "ignored", ["srno"] = "ignored", ["sno"] = "ignored",
        ["hsn"] = "ignored", ["hsncode"] = "ignored", ["mrp"] = "ignored", ["disc%"] = "ignored",
        ["dis%"] = "ignored", ["disc"] = "ignored", ["dis"] = "ignored",
        ["discount"] = "ignored", ["free"] = "ignored", ["freeqty"] = "ignored", ["fqty"] = "ignored",
        ["uom"] = "ignored", ["pack"] = "ignored", ["packing"] = "ignored", ["packsize"] = "ignored",
        ["mfg"] = "ignored", ["mfr"] = "ignored", ["mfgr"] = "ignored", ["manufacturer"] = "ignored",
        ["company"] = "ignored", ["scheme"] = "ignored", ["schm"] = "ignored",
        ["ptr"] = "ignored", ["pts"] = "ignored", ["srp"] = "ignored",
        ["cgst"] = "ignored", ["cgst%"] = "ignored", ["sgst"] = "ignored", ["sgst%"] = "ignored",
        ["igst"] = "ignored", ["igst%"] = "ignored",
        ["taxable"] = "ignored", ["taxablevalue"] = "ignored", ["taxableamount"] = "ignored"
    };

    private static bool IsTextColumn(string name) => name is "description" or "batch" or "expiry";

    private static readonly string[] DateFormats =
        ["d/M/yyyy", "d-M-yyyy", "d.M.yyyy", "yyyy-MM-dd", "d MMM yyyy", "d-MMM-yyyy"];

    internal static PurchaseInvoice Parse(IEnumerable<OcrToken> input)
    {
        var tokens = input.Where(token => !string.IsNullOrWhiteSpace(token.Text)).ToArray();
        var rows = GroupRows(tokens);
        var headerIndex = rows.FindIndex(row => FindColumns(row) is not null);
        var heading = rows.Take(headerIndex < 0 ? rows.Count : headerIndex).Select(ReadText).ToArray();

        var invoiceNumber = ReadUnique(heading, @"\b(?:(?:tax\s+)?invoice|bill|inv\.?)\s*(?:no\.?|number|#)\s*[:#-]?\s*([A-Z0-9][A-Z0-9/_-]*)\b");
        var dateText = ReadUnique(heading, @"(?:\binvoice\s+date|\bbill\s+date|^date)\s*[:#-]?\s*(\d{4}-\d{2}-\d{2}|\d{1,2}[./-]\d{1,2}[./-]\d{4}|\d{1,2}[ -][A-Z]{3}[ -]\d{4})\b");
        DateOnly? invoiceDate = DateOnly.TryParseExact(dateText, DateFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var parsedDate) ? parsedDate : null;
        var supplier = ReadUnique(heading, @"(?:supplier|vendor)(?:\s+name)?\s*:\s*(.+?)(?=\s+(?:gstin|invoice|date)\b|$)");
        var gstin = ReadSupplierGstin(heading);
        var footerIndex = headerIndex < 0 ? 0 : rows.FindIndex(headerIndex + 1, row => IsFooter(ReadText(row)));
        string[] footer = footerIndex < 0 ? [] : rows.Skip(footerIndex).Select(ReadText).ToArray();
        var subtotal = ReadMoney(footer, @"sub[\s-]*total|taxable\s+(?:total|value|amount)");
        var tax = ReadMoney(footer, @"(?:total\s+(?:gst|tax)|(?:gst|tax)\s+total)");
        if (tax is null)
        {
            var cgst = SumMoney(footer, "cgst");
            var sgst = SumMoney(footer, "sgst");
            var igst = SumMoney(footer, "igst");
            tax = (cgst, sgst, igst) switch
            {
                ({ } central, { } state, null) => central + state,
                (null, null, { } integrated) => integrated,
                _ => null
            };
        }
        var roundOff = ReadMoney(footer, RoundOffLabel);
        var total = ReadMoney(footer, @"grand\s+total|invoice\s+total|net\s+payable|amount\s+payable");

        var review = new List<string>();
        if (invoiceNumber is null) review.Add("Invoice number is missing or ambiguous.");
        if (invoiceDate is null) review.Add("Invoice date is missing or ambiguous.");
        if (supplier is null) review.Add("Supplier name is missing or ambiguous.");
        if (gstin is null) review.Add("Supplier GSTIN is missing or ambiguous.");
        if (subtotal is null || tax is null || total is null)
            review.Add("Invoice totals are incomplete or ambiguous.");
        if (tokens.Any(token => token.Score is < LowConfidence))
            review.Add("Some text has low OCR confidence.");

        var lines = new List<PurchaseInvoiceLine>();
        if (headerIndex >= 0)
        {
            var columns = FindColumns(rows[headerIndex])!;
            var end = footerIndex < 0 ? rows.Count : footerIndex;
            for (var index = headerIndex + 1; index < end; index++)
            {
                if (FindColumns(rows[index]) is not null)
                    continue;

                if (ReadLine(rows[index], columns) is { } line)
                    lines.Add(line);
                else
                    review.Add($"Check the unparsed row before line item {lines.Count + 1}.");
            }
        }
        if (lines.Count == 0)
            review.Add("No supported line items were found.");
        if (lines.Any(line => line.Quantity is null || line.UnitRate is null || line.Amount is null))
            review.Add("Some line items have missing numeric fields.");
        if (lines.Count > 0 && lines.All(line => line.Amount.HasValue) && subtotal is { } net
            && Math.Abs(lines.Sum(line => line.Amount!.Value) - net) > 0.05m)
            review.Add("Line amounts do not match the subtotal.");
        if (subtotal is { } beforeTax && tax is { } taxAmount && total is { } gross)
        {
            // A printed round-off may be signed or unsigned, so accept either direction.
            var gap = gross - (beforeTax + taxAmount);
            var adjustment = roundOff ?? 0m;
            if (Math.Abs(gap - adjustment) > 0.05m && Math.Abs(gap + adjustment) > 0.05m)
                review.Add("Subtotal plus tax does not match the grand total. Check rounding or adjustments.");
        }

        return new PurchaseInvoice(invoiceNumber, invoiceDate, supplier, gstin, subtotal, tax, total, roundOff,
            lines.AsReadOnly(), review.Distinct().ToArray());
    }

    private static List<List<OcrToken>> GroupRows(OcrToken[] tokens)
    {
        var rows = new List<List<OcrToken>>();
        double anchor = 0;
        var tolerance = tokens.Length == 0 ? 0 : tokens.Select(token => token.Height).Order()
            .ElementAt(tokens.Length / 2) * 0.55;

        foreach (var token in tokens.OrderBy(token => token.Middle))
        {
            if (rows.Count == 0 || token.Middle - anchor > tolerance)
            {
                rows.Add([]);
                anchor = token.Middle;
            }

            rows[^1].Add(token);
        }

        foreach (var row in rows)
            row.Sort((a, b) => a.X.CompareTo(b.X));

        return rows;
    }

    private static List<(string Name, int Left, int? Right)>? FindColumns(List<OcrToken> row)
    {
        var columns = new List<(string Name, int Left, int? Right)>();
        var offset = row.Select(word => word.Height).Order().ElementAt(row.Count / 2);
        for (var i = 0; i < row.Count; i++)
        {
            var current = Regex.Replace(row[i].Text, @"[^A-Za-z%]", "");
            var next = i + 1 < row.Count ? Regex.Replace(row[i + 1].Text, @"[^A-Za-z%]", "") : "";
            var key = current;
            if (next.Length > 0 && ColumnNames.ContainsKey(current + next))
            {
                key += next;
            }

            var combined = key.Length > current.Length;
            if (ColumnNames.TryGetValue(key, out var name))
                columns.Add((name, row[i].X - offset / 2, combined ? row[i + 1].Right : row[i].Right));

            if (combined)
                i++;
        }

        if (columns.Where(column => column.Name != "ignored").GroupBy(column => column.Name).Any(group => group.Count() > 1))
            return null;

        return columns.Any(c => c.Name == "description") && columns.Any(c => c.Name == "quantity")
            && columns.Any(c => c.Name == "amount") ? columns : null;
    }

    // Left-aligned text sits at or right of its header's left edge. Numbers are often right-aligned
    // instead, so they start left of the header but end inside it.
    private static int AssignColumn(OcrToken token, List<(string Name, int Left, int? Right)> columns)
    {
        if (token.Right is { } tokenRight)
        {
            for (var i = 0; i < columns.Count; i++)
            {
                var (name, left, headerRight) = columns[i];
                if (IsTextColumn(name) || headerRight is not { } right || token.X >= left)
                    continue;

                if (tokenRight >= left && tokenRight <= right + token.Height)
                    return i;
            }
        }

        return columns.FindLastIndex(column => column.Left <= token.X);
    }

    private static PurchaseInvoiceLine? ReadLine(List<OcrToken> row, List<(string Name, int Left, int? Right)> columns)
    {
        var cells = row.GroupBy(token => AssignColumn(token, columns))
            .Where(group => group.Key >= 0 && columns[group.Key].Name != "ignored")
            .ToDictionary(group => columns[group.Key].Name, group => ReadText(group));

        var description = cells.GetValueOrDefault("description");
        var quantity = ParseNumber(cells.GetValueOrDefault("quantity"));
        var rate = ParseNumber(cells.GetValueOrDefault("rate"));
        var amount = ParseNumber(cells.GetValueOrDefault("amount"));
        if (description is null || (quantity is null && rate is null && amount is null))
            return null;

        return new PurchaseInvoiceLine(description, cells.GetValueOrDefault("batch"),
            cells.GetValueOrDefault("expiry"), quantity, rate,
            ParseNumber(cells.GetValueOrDefault("tax")?.TrimEnd('%').Trim()), amount);
    }

    private static string ReadText(IEnumerable<OcrToken> words) => string.Join(' ', words.Select(word => word.Text));

    private static string? ReadUnique(IEnumerable<string> rows, string pattern)
    {
        var matches = rows.SelectMany(row => Regex.Matches(row, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            .Select(match => match.Groups[1].Value.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return matches.Length == 1 && matches[0].Length > 0 ? matches[0] : null;
    }

    private static string? ReadSupplierGstin(IEnumerable<string> rows)
    {
        const string gstin = @"([0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][0-9A-Z]Z[0-9A-Z])\b";
        var values = rows.ToArray();
        var explicitSupplier = ReadUnique(values, @"(?:supplier|vendor)\s+GSTIN\s*:?\s*" + gstin);
        if (explicitSupplier is not null)
            return explicitSupplier.ToUpperInvariant();

        if (values.Any(row => Regex.IsMatch(row, @"\b(?:supplier|vendor)\s+GSTIN\b", RegexOptions.IgnoreCase)))
            return null;

        var seller = values.TakeWhile(row => !Regex.IsMatch(row, @"\b(?:bill\s+to|ship\s+to|buyer|customer|recipient)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
        return ReadUnique(seller, @"\bGSTIN\s*:?\s*" + gstin)?.ToUpperInvariant();
    }

    private const string RoundOffLabel = @"round(?:ing)?[\s-]*off";

    private const string FooterLabel =
        @"sub[\s-]*total|taxable\s+(?:total|value|amount)|total\s+(?:gst|tax)|(?:gst|tax)\s+total|cgst|sgst|igst|" + RoundOffLabel + @"|grand\s+total|invoice\s+total|net\s+payable|amount\s+payable";

    private static bool IsFooter(string row) =>
        Regex.IsMatch(row, @"^(?:" + FooterLabel + @")\b(?:\s*[:=-]?\s*(?:₹|INR|Rs\.?)?\s*[-+]?\d|\s*:?\s*$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // A label may be followed by a tax rate such as "CGST 9%" or "CGST @ 2.5%" before the amount.
    private static decimal? ReadMoney(IEnumerable<string> footer, string label) =>
        ParseNumber(ReadUnique(footer, @"^(?:" + label + @")\b(?:\s*@?\s*\d+(?:\.\d+)?\s*%)?\s*[:=]?\s*(?:₹|INR|Rs\.?)?\s*([+-]?\d[\d,.]*)\s*$"));

    // Sums one amount per matching row, for invoices that list a row for each tax slab.
    // Any matching row without a readable amount makes the whole sum unknown.
    private static decimal? SumMoney(string[] footer, string label)
    {
        var matching = footer.Where(row => Regex.IsMatch(row, @"^(?:" + label + @")\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)).ToArray();
        if (matching.Length == 0)
            return null;

        var amounts = matching.Select(row => ReadMoney([row], label)).ToArray();
        return amounts.All(amount => amount.HasValue) ? amounts.Sum(amount => amount!.Value) : null;
    }

    private static decimal? ParseNumber(string? text)
    {
        if (text is null || !NumberPattern().IsMatch(text.Trim()))
            return null;

        return decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowThousands |
            NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    [GeneratedRegex(@"^[+-]?(?:[0-9]{1,12}|[0-9]{1,3}(?:,[0-9]{3}){1,3}|[0-9]{1,2}(?:,[0-9]{2}){1,4},[0-9]{3})(?:\.[0-9]{1,4})?$")]
    private static partial Regex NumberPattern();
}
