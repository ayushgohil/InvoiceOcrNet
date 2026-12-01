using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using InvoiceOcrNet;

if (args.Length != 1)
{
    Console.Error.WriteLine("Usage: InvoiceOcrNet.Cli <invoice.png|invoice.jpg|invoice.pdf>");
    return 2;
}

string? tempDirectory = null;
try
{
    var input = Path.GetFullPath(args[0]);
    if (!File.Exists(input))
        throw new FileNotFoundException("Invoice file was not found.", input);

    if (string.Equals(Path.GetExtension(input), ".pdf", StringComparison.OrdinalIgnoreCase))
    {
        tempDirectory = Directory.CreateTempSubdirectory("invoiceocrnet-").FullName;
        input = await RenderSinglePage(input, tempDirectory);
    }

    using var reader = new PurchaseInvoiceReader();
    var invoice = reader.ReadImage(input);
    Console.WriteLine(JsonSerializer.Serialize(invoice, new JsonSerializerOptions(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    }));
    return 0;
}
catch (Exception exception)
{
    Console.Error.WriteLine(exception.Message);
    return 1;
}
finally
{
    if (tempDirectory is not null)
        Directory.Delete(tempDirectory, recursive: true);
}

static async Task<string> RenderSinglePage(string input, string directory)
{
    var startInfo = new ProcessStartInfo("pdftoppm")
    {
        UseShellExecute = false,
        RedirectStandardError = true
    };
    foreach (var argument in new[] { "-f", "1", "-l", "2", "-scale-to", "2000", "-png",
        input, Path.Combine(directory, "page") })
    {
        startInfo.ArgumentList.Add(argument);
    }

    using var renderer = new Process { StartInfo = startInfo };
    try
    {
        renderer.Start();
    }
    catch (Win32Exception exception)
    {
        throw new InvalidOperationException("PDF input requires Poppler's pdftoppm on PATH.", exception);
    }

    var error = renderer.StandardError.ReadToEndAsync();
    await renderer.WaitForExitAsync();
    if (renderer.ExitCode != 0)
        throw new InvalidDataException($"Could not render the PDF. {(await error).Trim()}");

    var pages = Directory.GetFiles(directory, "page-*.png");
    if (pages.Length != 1)
        throw new InvalidDataException("The sample CLI supports single-page PDF invoices.");

    return pages[0];
}
