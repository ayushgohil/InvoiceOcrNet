using RapidOcrNet;
using SkiaSharp;

namespace InvoiceOcrNet;

/// <summary>Reads Indian pharmacy purchase invoices with local OCR.</summary>
public sealed partial class PurchaseInvoiceReader : IDisposable
{
    private float threshold = 0.75f;
    public float ConfidenceThreshold
    {
        get => threshold;
        init => threshold = value is >= 0 and <= 1 ? value :
            throw new ArgumentOutOfRangeException(nameof(ConfidenceThreshold));
    }

    private readonly RapidOcr ocr = new();
    private readonly object gate = new();
    private bool disposed;

    public PurchaseInvoiceReader()
    {
        try
        {
            var models = Path.Combine(AppContext.BaseDirectory, "models", "v5");
            ocr.InitModels(
                Path.Combine(models, "ch_PP-OCRv5_mobile_det.onnx"),
                Path.Combine(models, "ch_PP-LCNet_x0_25_textline_ori_cls_mobile.onnx"),
                Path.Combine(models, "latin_PP-OCRv5_rec_mobile_infer.onnx"),
                Path.Combine(models, "ppocrv5_latin_dict.txt"));
        }
        catch
        {
            ocr.Dispose();
            throw;
        }
    }

    /// <summary>Extracts a draft from a raster image such as a PNG or JPEG.</summary>
    public PurchaseInvoice ReadImage(string path) => ReadPage(path, false, true);

    private PurchaseInvoice ReadPage(string path, bool continuation, bool finalPage)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        OcrResult result;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            result = ocr.Detect(path, RapidOcrOptions.Default with { ReturnWordBox = true });
        }

        var words = result.TextBlocks.SelectMany(block =>
            block.WordResults is { Length: > 0 } wordResults
                ? wordResults.Select(word => ToToken(word.Text, word.BoxPoints, word.Score))
                : [ToToken(block.Text, block.BoxPoints, block.CharScores is { Length: > 0 } scores
                    ? scores.Average() : null)]);

        return PurchaseInvoiceParser.Parse(words, continuation, finalPage, ConfidenceThreshold);
    }

    private static OcrToken ToToken(string text, SKPointI[] points, float? score) =>
        new(text, points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.Y), score, points.Max(p => p.X));

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed)
                return;

            disposed = true;
            ocr.Dispose();
        }
    }
}
