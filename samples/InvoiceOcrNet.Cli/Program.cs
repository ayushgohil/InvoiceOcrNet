using System.Text.Json;
using InvoiceOcrNet;

if (args.Length != 1)
{
    Console.Error.WriteLine("Usage: InvoiceOcrNet.Cli <invoice.png|invoice.jpg|invoice.pdf>");
    return 2;
}
try
{
    using var reader = new PurchaseInvoiceReader();
    var invoice = await reader.ReadAsync(args[0]);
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
