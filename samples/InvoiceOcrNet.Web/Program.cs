using InvoiceOcrNet;
using Microsoft.AspNetCore.Http.Features;
using SkiaSharp;

const int fileLimit = 10 * 1024 * 1024;
const int requestLimit = fileLimit + 64 * 1024;
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = requestLimit);
builder.Services.Configure<FormOptions>(options => options.MultipartBodyLengthLimit = requestLimit);
builder.Services.AddSingleton(_ => new PurchaseInvoiceReader { MaxPdfPages = 12 });
builder.Services.AddSingleton(_ => new SemaphoreSlim(1, 1));

var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapGet("/api/sample", () => Results.File(Path.Combine(AppContext.BaseDirectory, "sample.png"), "image/png"));
app.MapPost("/api/invoices/extract", Extract);
app.Run();

static async Task<IResult> Extract(HttpContext context, PurchaseInvoiceReader reader, SemaphoreSlim slot)
{
    context.Response.Headers.CacheControl = "no-store";
    var request = context.Request;
    var aborted = context.RequestAborted;
    if (request.ContentLength > requestLimit)
        return Error(413, "Upload a file up to 10 MiB.");
    if (!request.HasFormContentType || !request.ContentType!.StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase))
        return Error(415, "Send a multipart form with a file field.");

    IFormCollection form;
    try
    {
        form = await request.ReadFormAsync(aborted);
    }
    catch (BadHttpRequestException ex)
    {
        return Error(ex.StatusCode, "The upload was rejected. Check the format and file size.");
    }
    catch (InvalidDataException)
    {
        return Error(400, "Malformed multipart form.");
    }

    if (form.Files.Count != 1 || form.Files.GetFile("file") is not { Length: > 0 } file)
        return Error(400, "Choose one nonempty file in the file field.");
    if (file.Length > fileLimit)
        return Error(413, "Upload a file up to 10 MiB.");

    if (!await slot.WaitAsync(0, aborted))
        return Error(429, "Another invoice is processing. Try again shortly.");

    try
    {
        await using var input = file.OpenReadStream();
        var header = new byte[8];
        int count = await input.ReadAtLeastAsync(header, header.Length, false, aborted);
        input.Position = 0;
        if (!header.AsSpan(0, count).StartsWith("%PDF-"u8))
        {
            using var codec = SKCodec.Create(input);
            if (codec is null || codec.EncodedFormat is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg))
                return Error(415, "Choose a valid PNG, JPEG or PDF.");
            if ((long)codec.Info.Width * codec.Info.Height > 24_000_000)
                return Error(413, "Resize the image to 24 megapixels or less.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        await using var content = file.OpenReadStream();
        var invoice = await reader.ReadAsync(content, timeout.Token);
        return Results.Ok(invoice);
    }
    catch (OperationCanceledException) when (!aborted.IsCancellationRequested)
    {
        return Error(504, "Processing timed out. Try a smaller document.");
    }
    catch (InvalidOperationException ex) when (ex.InnerException is System.ComponentModel.Win32Exception)
    {
        return Error(503, "PDF support requires Poppler's pdftoppm on PATH.");
    }
    catch (InvalidDataException ex)
    {
        return Error(422, ex.Message switch
        {
            "Conflicting invoice details across PDF pages." => ex.Message,
            "PDF page limit exceeded." => "Upload a PDF with at most 12 pages.",
            _ => "Could not read the document. Check that the file is complete and unlocked."
        });
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Extraction")
            .LogError("Invoice processing failed ({Type})", ex.GetType().Name);
        return Error(500, "Extraction failed. Check the file and the local OCR installation.");
    }
    finally
    {
        slot.Release();
    }
}

static IResult Error(int status, string message) => Results.Problem(statusCode: status, detail: message);
