using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Platform;

namespace Robuster.App.Controls;

public sealed class VectorIcon : Control
{
    public static readonly StyledProperty<string> KindProperty =
        AvaloniaProperty.Register<VectorIcon, string>(nameof(Kind), "server");

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<VectorIcon>();

    private static readonly Lazy<Dictionary<string, IconDefinition>> Definitions = new(LoadDefinitions);

    static VectorIcon()
    {
        AffectsRender<VectorIcon>(KindProperty, ForegroundProperty);
    }

    public string Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (!Definitions.Value.TryGetValue(Kind, out var definition)) return;

        var scale = Math.Min(Bounds.Width / definition.Width, Bounds.Height / definition.Height);
        if (scale <= 0) return;
        var offsetX = (Bounds.Width - definition.Width * scale) / 2;
        var offsetY = (Bounds.Height - definition.Height * scale) / 2;

        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offsetX, offsetY)))
        {
            foreach (var path in definition.Paths)
            {
                var stroke = ResolveBrush(path.Stroke);
                var pen = stroke == null ? null : new Pen(stroke, path.StrokeWidth)
                {
                    LineCap = PenLineCap.Round,
                    LineJoin = PenLineJoin.Round
                };
                context.DrawGeometry(ResolveBrush(path.Fill), pen, path.Geometry);
            }
        }
    }

    private IBrush? ResolveBrush(string value) => value switch
    {
        "none" => null,
        "currentColor" => Foreground ?? Brushes.Black,
        _ => Brush.Parse(value)
    };

    private static Dictionary<string, IconDefinition> LoadDefinitions()
    {
        using var stream = AssetLoader.Open(new Uri("avares://Robuster.App/Assets/Icons.svg"));
        var document = XDocument.Load(stream);
        XNamespace ns = "http://www.w3.org/2000/svg";
        return document.Root!.Elements(ns + "symbol").ToDictionary(
            symbol => symbol.Attribute("id")!.Value,
            symbol =>
            {
                var viewBox = symbol.Attribute("viewBox")!.Value.Split(' ').Select(value => double.Parse(value, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                var paths = symbol.Elements(ns + "path").Select(path => new IconPath(
                    Geometry.Parse(path.Attribute("d")!.Value),
                    path.Attribute("fill")?.Value ?? "none",
                    path.Attribute("stroke")?.Value ?? "currentColor",
                    double.Parse(path.Attribute("stroke-width")?.Value ?? "1.7", System.Globalization.CultureInfo.InvariantCulture)
                )).ToArray();
                return new IconDefinition(viewBox[2], viewBox[3], paths);
            });
    }

    private sealed record IconDefinition(double Width, double Height, IconPath[] Paths);
    private sealed record IconPath(Geometry Geometry, string Fill, string Stroke, double StrokeWidth);
}
