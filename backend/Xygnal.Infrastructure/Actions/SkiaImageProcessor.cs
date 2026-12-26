using SkiaSharp;
using Xygnal.Application.Actions;

namespace Xygnal.Infrastructure.Actions;

public sealed class SkiaImageProcessor : IImageProcessor
{
    public byte[] CleanJpeg(string base64)
    {
        if (base64.Length > 5_592_408) throw new RuleException(400, "Images must be 4 MiB or smaller.");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(base64); }
        catch (FormatException) { throw new RuleException(400, "Upload a JPEG."); }
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        if (codec == null || codec.EncodedFormat != SKEncodedImageFormat.Jpeg ||
            codec.Info.Width is < 320 or > 1440 || codec.Info.Height <= 0 ||
            (double)codec.Info.Width / codec.Info.Height is < 0.8 or > 1.91 ||
            codec.EncodedOrigin != SKEncodedOrigin.TopLeft)
            throw new RuleException(400, "Use an upright JPEG 320–1440 pixels wide with aspect ratio 4:5 to 1.91:1.");
        using var bmp = new SKBitmap(codec.Info);
        if (codec.GetPixels(bmp.Info, bmp.GetPixels()) != SKCodecResult.Success)
            throw new RuleException(400, "The JPEG is incomplete.");
        using var clean = bmp.Encode(SKEncodedImageFormat.Jpeg, 93);
        return clean?.ToArray() ?? throw new RuleException(400, "Could not process the JPEG.");
    }
}
