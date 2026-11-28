using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WinMiniPrint;

internal static class PhotoComposer
{
    private const int OutputWidth = 640;
    private const int OutputHeight = 1608;
    private const int ContentWidth = 634;
    private const int ContentHeight = 1596;
    private const int EdgeShift = 4;

    // Must be called on the WPF UI thread because the editable Canvas is rendered directly.
    public static byte[] CreateJpeg(Canvas editableFrame, bool enhance)
    {
        editableFrame.UpdateLayout();

        // Keep the printer-resolution capture at the same X/Y scaling as before.
        // PreviewScale and PreviewRotation are explicitly centered on the frame,
        // so UniformToFill's wider painted bounds cannot shift transforms.
        var capturedContent = new RenderTargetBitmap(ContentWidth, ContentHeight,
            96.0 * ContentWidth / editableFrame.Width,
            96.0 * ContentHeight / editableFrame.Height,
            PixelFormats.Pbgra32);
        capturedContent.Render(editableFrame);
        BitmapSource content = capturedContent;
        if (enhance)
            content = Enhance(content);

        // The printer expects the image rotated 180 degrees and padded to its full raster.
        var rotatedVisual = new DrawingVisual();
        using (DrawingContext drawing = rotatedVisual.RenderOpen())
        {
            drawing.DrawRectangle(Brushes.White, null, new Rect(0, 0, OutputWidth, OutputHeight));
            drawing.PushTransform(new RotateTransform(180, OutputWidth / 2.0, OutputHeight / 2.0));
            drawing.DrawImage(content, new Rect(3, 6, ContentWidth, ContentHeight));
            drawing.Pop();
        }

        var rotated = new RenderTargetBitmap(OutputWidth, OutputHeight, 96, 96, PixelFormats.Pbgra32);
        rotated.Render(rotatedVisual);
        var rgb = new FormatConvertedBitmap(rotated, PixelFormats.Bgr32, null, 0);
        int stride = OutputWidth * 4;
        byte[] pixels = new byte[stride * OutputHeight];
        rgb.CopyPixels(pixels, stride, 0);

        // The PV-223 firmware expects four shifted rows and edge-row fill around its 634x1596 image.
        byte[] shifted = new byte[pixels.Length];
        for (int y = 0; y < OutputHeight; y++)
        {
            int sourceY = y < 10 ? 6 : y >= OutputHeight - EdgeShift ? OutputHeight - 7 : y - EdgeShift;
            Buffer.BlockCopy(pixels, sourceY * stride, shifted, y * stride, stride);
        }

        BitmapSource finalImage = BitmapSource.Create(OutputWidth, OutputHeight, 96, 96,
            PixelFormats.Bgr32, null, shifted, stride);
        finalImage.Freeze();
        var encoder = new JpegBitmapEncoder { QualityLevel = 90 };
        encoder.Frames.Add(BitmapFrame.Create(finalImage));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static BitmapSource Enhance(BitmapSource input)
    {
        var converted = new FormatConvertedBitmap(input, PixelFormats.Pbgra32, null, 0);
        int width = converted.PixelWidth;
        int height = converted.PixelHeight;
        int stride = width * 4;
        byte[] source = new byte[stride * height];
        converted.CopyPixels(source, stride, 0);

        long luminanceTotal = 0;
        int count = width * height;
        for (int i = 0; i < source.Length; i += 4)
            luminanceTotal += (long)(0.114 * source[i] + 0.587 * source[i + 1] + 0.299 * source[i + 2]);
        double mean = count == 0 ? 128 : luminanceTotal / (double)count;
        double gamma = Math.Clamp(0.72 + 0.0012 * mean, 0.75, 0.95);
        byte[] lookup = new byte[256];
        for (int value = 0; value < lookup.Length; value++)
            lookup[value] = (byte)Math.Clamp((int)Math.Round(255 * Math.Pow(value / 255.0, gamma)), 0, 255);
        for (int i = 0; i < source.Length; i += 4)
        {
            source[i] = lookup[source[i]];
            source[i + 1] = lookup[source[i + 1]];
            source[i + 2] = lookup[source[i + 2]];
        }

        // A compact separable Gaussian approximation to Pillow's radius-2 unsharp mask.
        int[] kernel = [1, 4, 6, 4, 1];
        byte[] horizontal = new byte[source.Length];
        byte[] blurred = new byte[source.Length];
        Blur(source, horizontal, width, height, stride, kernel, horizontal: true);
        Blur(horizontal, blurred, width, height, stride, kernel, horizontal: false);
        for (int i = 0; i < source.Length; i += 4)
        {
            for (int channel = 0; channel < 3; channel++)
            {
                int difference = source[i + channel] - blurred[i + channel];
                if (Math.Abs(difference) > 2)
                    source[i + channel] = (byte)Math.Clamp((int)Math.Round(source[i + channel] + difference * 0.5), 0, 255);
            }
        }

        BitmapSource enhanced = BitmapSource.Create(width, height, input.DpiX, input.DpiY,
            PixelFormats.Pbgra32, null, source, stride);
        enhanced.Freeze();
        return enhanced;
    }

    private static void Blur(byte[] input, byte[] output, int width, int height, int stride,
        int[] kernel, bool horizontal)
    {
        const int divisor = 16;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int target = y * stride + x * 4;
                for (int channel = 0; channel < 3; channel++)
                {
                    int sum = 0;
                    for (int k = -2; k <= 2; k++)
                    {
                        int sx = horizontal ? Math.Clamp(x + k, 0, width - 1) : x;
                        int sy = horizontal ? y : Math.Clamp(y + k, 0, height - 1);
                        sum += input[sy * stride + sx * 4 + channel] * kernel[k + 2];
                    }
                    output[target + channel] = (byte)((sum + divisor / 2) / divisor);
                }
                output[target + 3] = input[target + 3];
            }
        }
    }
}
