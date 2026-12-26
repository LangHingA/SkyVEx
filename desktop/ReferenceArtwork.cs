using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace SkyVEx.Desktop;

public sealed class ReferenceArtwork : Control
{
    internal const double DirectoryTextScale = 1120.0 / 1920;
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg";
    private static readonly (Geometry Shape, IBrush Brush)[] Paths = LoadPaths();

    public static readonly StyledProperty<double> CategoryPositionProperty =
        AvaloniaProperty.Register<ReferenceArtwork, double>(nameof(CategoryPosition));

    static ReferenceArtwork() => AffectsRender<ReferenceArtwork>(CategoryPositionProperty);

    public double CategoryPosition
    {
        get => GetValue(CategoryPositionProperty);
        set => SetValue(CategoryPositionProperty, value);
    }

    public string Section { get; set; } = "Header";

    public override void Render(DrawingContext context)
    {
        if (Section == "Header")
        {
            var gradient = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = [new GradientStop(Color.Parse("#15406A"), 0), new GradientStop(Color.Parse("#2F6799"), 1)]
            };
            context.DrawRectangle(gradient, null, new Rect(0, 0, 1920, 88));
            foreach (var (shape, brush) in Paths)
                if (shape.Bounds.Y < 88 && shape.Bounds.X < 200)
                    context.DrawGeometry(brush, null, shape);
            return;
        }

        if (Section == "Library")
        {
            context.DrawRectangle(Brush.Parse("#2B6293"), null, new Rect(Bounds.Size));
            context.DrawRectangle(Brush.Parse("#235584"), null, new Rect(0, 0, 300, 36));
            context.DrawRectangle(Brush.Parse("#235584"), null, new Rect(7, 43, 286, 38));
            const double tabWidth = 286.0 / 4;
            double x = 7 + tabWidth * CategoryPosition;
            // At either end the selection compresses against the edge before settling.
            double left = Math.Max(7, x);
            double right = Math.Min(293, x + tabWidth);
            context.DrawRectangle(Brush.Parse("#15406A"), null, new Rect(left, 43, right - left, 38));
            if (UiLanguage.Code == "en")
            {
                DrawLabel(context, "Library", 150, 18, 22);
                string[] labels = ["Terrain", "Models", "Textures", "Audio"];
                for (int i = 0; i < labels.Length; i++)
                    DrawLabel(context, labels[i], 7 + (i + .5) * tabWidth, 62, 15);
                return;
            }
            using var offset = context.PushTransform(Matrix.CreateTranslation(-28, -160));
            foreach (var (shape, brush) in Paths)
            {
                if (shape.Bounds.Y < 160 || shape.Bounds.Y >= 240) continue;
                if (shape.Bounds.Y < 196)
                {
                    context.DrawGeometry(brush, null, shape);
                    continue;
                }

                // Keep the SVG lettering centered in the taller category buttons.
                var center = shape.Bounds.Center;
                double tabCenter = 35 + (Math.Floor((center.X - 35) / tabWidth) + .5) * tabWidth;
                using var scale = context.PushTransform(Matrix.CreateTranslation(-center.X, -center.Y)
                    * Matrix.CreateScale(1.25, 1.25) * Matrix.CreateTranslation(tabCenter, 222));
                context.DrawGeometry(brush, null, shape);
            }
            return;
        }
        double fieldY = Section == "Export" ? 14 : 28;
        var field = Brush.Parse("#2B6293");
        context.DrawRectangle(field, null, new Rect(Bounds.Width - 134, fieldY, 60, 30));
        context.DrawRectangle(field, null, new Rect(Bounds.Width - 60, fieldY, 60, 30));

        bool export = Section == "Export";
        if (UiLanguage.Code == "en")
        {
            DrawLabel(context, export ? "Output" : "Game", 52, fieldY + 15, 21);
            DrawLabel(context, "Browse", Bounds.Width - 104, fieldY + 15, 15);
            DrawLabel(context, export ? "Export" : "Scan", Bounds.Width - 30, fieldY + 15, 15);
            return;
        }
        foreach (var (shape, brush) in Paths)
        {
            if (export ? shape.Bounds.Y < 1000 : shape.Bounds.Y < 88 || shape.Bounds.Y >= 160)
                continue;

            double x = shape.Bounds.X > 1700 ? Bounds.Width - 1892 : -28;
            using var position = context.PushTransform(Matrix.CreateTranslation(x, export ? -1008 : -88));
            context.DrawGeometry(brush, null, shape);
        }
    }

    private static void DrawLabel(DrawingContext context, string label, double x, double y, double size)
    {
        var text = new FormattedText(label, System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, new Typeface(FontFamily.Default, weight: FontWeight.Bold), size, Brushes.White);
        context.DrawText(text, new Point(x - text.Width / 2, y - text.Height / 2));
    }

    private static (Geometry, IBrush)[] LoadPaths()
    {
        using var stream = typeof(ReferenceArtwork).Assembly.GetManifestResourceStream("SkyVEx.Reference.svg")!;
        var document = XDocument.Load(stream);
        return document.Descendants(Svg + "path")
            .Where(path => (string?)path.Attribute("id") != "矢量 1").Select(path =>
        {
            var geometry = Geometry.Parse((string)path.Attribute("d")!);
            var brush = new SolidColorBrush(Colors.White, path.Attribute("fill-opacity") == null ? 1 : .8);
            return (geometry, (IBrush)brush);
        }).ToArray();
    }
}
