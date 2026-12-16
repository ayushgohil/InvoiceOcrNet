# InvoiceOcrNet

InvoiceOcrNet is an open-source .NET 10 library for extracting structured data from Indian pharmacy purchase invoices. It runs locally with [RapidOcrNet](https://github.com/BobLd/RapidOcrNet) and requires no OCR API key.

The preview reads images and multi-page PDFs with labeled invoice fields and a horizontal line-item table. It extracts invoice number and date, supplier name and GSTIN, subtotal, tax, round-off and grand total, plus product description, batch, expiry, quantity, unit rate, GST percentage and amount for each recognized row.

## Web playground and REST API (v0.5 preview)

Install the .NET 10 SDK. For PDF support, put Poppler's `pdftoppm` on PATH. From the repository root run

```sh
dotnet run --project samples/InvoiceOcrNet.Web -- --urls http://127.0.0.1:5080
```

Open [the playground](http://127.0.0.1:5080/). It starts by sending the fictional PNG through the same extraction endpoint used for uploads. Compare the preview with the extracted fields, check warnings and edit line items using the pencil buttons. Edits live only in the tab. Download the line items as CSV or use JSON for the full review. The JSON contains the editable `invoice` plus `originalExtraction`, including the original confidence and warnings. Edits do not rerun validation or change printed totals automatically.

This sample is an unauthenticated local tool for trusted invoices. Keep it on loopback. It uses local OCR and temporary files, with no upload history or external OCR service. The web host accepts one extraction at a time and requests cancellation after two minutes. An in-progress OCR call can finish before cancellation takes effect.

### Extract an invoice

```sh
curl -F "file=@samples/fixtures/pharmacy-invoice.png" http://127.0.0.1:5080/api/invoices/extract
```

`POST /api/invoices/extract` accepts one multipart field named `file` (PNG, JPEG or PDF). Limits are 10 MiB, 24 megapixels per image and 12 PDF pages. The library's `MaxPdfPages` is optional and defaults to no page cap. The response is a camel-case `PurchaseInvoice` with `lineItems`, `confidence`, `warnings` and `requiresReview`. `GET /api/sample` returns the PNG. Handle errors by HTTP status and, when available, the problem response's `detail` field.

| Status | Meaning |
| --- | --- |
| 400 / 415 | Missing or malformed upload / unsupported format |
| 413 / 422 | File or image too large / unreadable document, conflicting invoice details or page limit exceeded |
| 429 | Reader busy |
| 503 / 504 | PDF renderer unavailable / processing timed out |

The browser sample has no JavaScript build step. CI runs `tests/web-smoke.cjs` with Chrome and Playwright Core against the running server, including upload failures, editing and exports.

## Try the CLI

Install the .NET 10 SDK. The sample CLI accepts PNG and JPEG images. For PDFs, install Poppler and put its `pdftoppm` executable on your PATH. The CLI renders pages locally and prints the extracted fields and review flags as JSON.

```sh
dotnet run --project samples/InvoiceOcrNet.Cli -- samples/fixtures/pharmacy-invoice.png
dotnet run --project samples/InvoiceOcrNet.Cli -- samples/fixtures/pharmacy-invoice.pdf
```

The fixtures are fictional. Run the parser unit tests, which need no OCR models, with:

```sh
dotnet test tests/InvoiceOcrNet.Tests
```

Run the image-to-fields check with:

```sh
dotnet run --project tests/InvoiceOcrNet.Checks -- samples/fixtures/pharmacy-invoice.png
```

## Use it in a .NET app

Add a project reference to `src/InvoiceOcrNet/InvoiceOcrNet.csproj` while developing against the source. Reference RapidOcrNet 4.2.0 directly from the host project as well, so its build targets copy the OCR models into your app output and publish directories. ReadAsync accepts paths, byte arrays and streams (from the current position, left open). PDF input requires Poppler's pdftoppm on PATH. Temporary files include all rendered pages and are removed after processing. Cancellation interrupts copying and external tools, and takes effect between OCR calls. Set EnhanceScans = true on construction for optional ImageMagick 7 (magick on PATH) orientation retries, deskew and median filtering. The reader compares recognized fields and review counts against the original. Verify enhanced results before use.

```csharp
using InvoiceOcrNet;

using var reader = new PurchaseInvoiceReader();
PurchaseInvoice draft = await reader.ReadAsync("purchase-invoice.pdf");

Console.WriteLine($"{draft.InvoiceNumber}: {draft.LineItems.Count} lines");
foreach (string reason in draft.ReviewReasons)
    Console.WriteLine(reason);
```

Reuse the reader across documents to avoid reloading the OCR models. Calls using the same reader serialize OCR inference. For an HMIS integration, map the result to a GRN draft, match products against your catalog, and confirm quantities received and the extracted values during review.

## Preview scope

The parser expects an English-label layout with a recognizable item, quantity and amount header, and separate footer rows. It keeps expiry as printed and uses day-first dates for Indian-style dates. Unknown or ambiguous fields are returned as null. Review flags surface low OCR confidence, skipped rows, missing values and total mismatches. Verify results against your supplier layouts before relying on them in production.

### v0.2 preview

Line items also expose HSN code, manufacturer, pack size, MRP, free quantity, discount percentage and amount, taxable amount and separate CGST, SGST and IGST amounts and percentages. Use explicit discount headers such as `Disc %` and `Disc Amt`. Plain `Disc` is ambiguous and ignored. Bare CGST, SGST and IGST headers denote amounts. A percent sign denotes a rate.

Numeric day-first dates with two-digit years use 2000–2099. Explicit round-off signs are respected. Missing batches and expiry dates trigger review. Two adjacent header rows containing recognized labels can be combined. A nearby description-only row after an item is appended and flagged for verification.

### v0.3 preview

Use one invoice per PDF with a table header on each item page, supplier details on the first page and invoice totals on the last. Rows are appended in page order. Check page warnings for missing tables or conflicting identifiers. Repeated items are retained. Other wrapped line items, standalone GRN documents and ledger extraction are outside this preview. The package can be built locally with `dotnet pack src/InvoiceOcrNet -c Release`.

## Reviewing a draft in v0.4

Set `ConfidenceThreshold` on the reader (0–1, default 0.75). Check `RequiresReview` and enumerate `Warnings` for code, field, message and optional one-based line number. Existing parser messages use REVIEW. Confidence entries use the minimum OCR score for a cell or matching header/footer row, including labels. Missing scores are omitted. Scores describe OCR evidence, not probabilities of correctness.

Checks assume pre-tax amounts unless TaxableAmount is printed, a 0.05 tolerance and numeric month/year expiry (MM/YY or MM/YYYY). Expiry is compared to the invoice month or UTC month if undated. GSTIN validation checks the check digit only. A warning never changes the extracted value. The fictional fixture intentionally retains its invalid check digit.

## License

Apache-2.0. InvoiceOcrNet uses [RapidOcrNet](https://github.com/BobLd/RapidOcrNet) for OCR. The upstream project documents its credits for RapidOCR, PaddleOCR models, PdfPig and PContour in its [README](https://github.com/BobLd/RapidOcrNet#notice).
