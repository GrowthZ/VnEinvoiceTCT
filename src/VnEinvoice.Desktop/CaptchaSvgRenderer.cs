using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;
using System.Xml.Linq;

namespace VnEinvoice.Desktop;

public static class CaptchaSvgRenderer
{
    public static byte[] ToPng(DrawingImage image)
    {
        var width = (int)Math.Ceiling(image.Width);
        var height = (int)Math.Ceiling(image.Height);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen()) context.DrawImage(image, new Rect(0, 0, width, height));
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
    }

    public static DrawingImage Render(string svg)
    {
        using var input = new StringReader(svg);
        using var reader = XmlReader.Create(input, new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 250_000 });
        var root = XDocument.Load(reader).Root ?? throw new InvalidDataException("CAPTCHA không hợp lệ.");
        if (root.Name.LocalName != "svg") throw new InvalidDataException("CAPTCHA không phải SVG được hỗ trợ.");
        var viewBox = Rect.Parse((string?)root.Attribute("viewBox") ?? "0,0,200,40");
        if (viewBox.Width <= 0 || viewBox.Height <= 0 || viewBox.Width > 1000 || viewBox.Height > 500) throw new InvalidDataException("Kích thước CAPTCHA không hợp lệ.");
        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(viewBox)));
        // Render only paths and solid colors from the observed captcha format; no scripts, links, fonts or external resources.
        foreach (var element in root.Elements())
        {
            if (element.Name.LocalName != "path" || element.Attributes().Any(a => a.Name.LocalName is not ("d" or "fill" or "stroke" or "stroke-width")))
                throw new InvalidDataException("Định dạng CAPTCHA đã thay đổi. Vui lòng mở cổng Thuế chính thức.");
            var geometry = Geometry.Parse((string?)element.Attribute("d") ?? throw new InvalidDataException("CAPTCHA thiếu đường nét."));
            var stroke = Brush((string?)element.Attribute("stroke"));
            var width = element.Attribute("stroke-width") == null ? 1 : double.Parse(element.Attribute("stroke-width")!.Value, CultureInfo.InvariantCulture);
            if (!double.IsFinite(width) || width <= 0 || width > 20) throw new InvalidDataException("CAPTCHA có đường nét không hợp lệ.");
            drawing.Children.Add(new GeometryDrawing(Brush((string?)element.Attribute("fill") ?? "#000"), stroke == null ? null : new Pen(stroke, width), geometry));
        }
        drawing.ClipGeometry = new RectangleGeometry(viewBox);
        var image = new DrawingImage(drawing); image.Freeze(); return image;
    }
    private static Brush? Brush(string? color)
    {
        if (color is null or "none") return null;
        if (!System.Text.RegularExpressions.Regex.IsMatch(color, "^#[0-9a-fA-F]{3}([0-9a-fA-F]{3})?$")) throw new InvalidDataException("CAPTCHA có màu không được hỗ trợ.");
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)); brush.Freeze(); return brush;
    }
}
