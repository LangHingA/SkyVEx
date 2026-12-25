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

    public int SelectedCategory { get; set; }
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
                if (shape.Bounds.Y < 88)
                    context.DrawGeometry(brush, null, shape);
            return;
        }

        if (Section == "Library")
        {
            context.DrawRectangle(Brush.Parse("#2B6293"), null, new Rect(Bounds.Size));
            context.DrawRectangle(Brush.Parse("#235584"), null, new Rect(0, 0, 300, 36));
            context.DrawRectangle(Brush.Parse("#235584"), null, new Rect(7, 43, 286, 30));
            double[] positions = [7, 80, 153, 227];
            context.DrawRectangle(Brush.Parse("#15406A"), null, new Rect(positions[SelectedCategory], 43, SelectedCategory < 2 ? 65 : 66, 30));
            using var offset = context.PushTransform(Matrix.CreateTranslation(-28, -160));
            foreach (var (shape, brush) in Paths)
                if (shape.Bounds.Y >= 160 && shape.Bounds.Y < 240)
                    context.DrawGeometry(brush, null, shape);
            return;
        }
        double fieldY = Section == "Export" ? 14 : 28;
        var field = Brush.Parse("#2B6293");
        context.DrawRectangle(field, null, new Rect(Bounds.Width - 134, fieldY, 60, 30));
        context.DrawRectangle(field, null, new Rect(Bounds.Width - 60, fieldY, 60, 30));

        bool export = Section == "Export";
        foreach (var (shape, brush) in Paths)
        {
            if (export ? shape.Bounds.Y < 1000 : shape.Bounds.Y < 88 || shape.Bounds.Y >= 160)
                continue;

            double x = shape.Bounds.X > 1700 ? Bounds.Width - 1892 : -28;
            using var position = context.PushTransform(Matrix.CreateTranslation(x, export ? -1008 : -88));
            context.DrawGeometry(brush, null, shape);
        }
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
