using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace SkyVEx.Desktop;

public sealed class PreviewSurface : Control
{
    private static readonly IBrush BackgroundBrush = Brush.Parse("#204D76");
    private static readonly Pen GridPen = new(Brush.Parse("#38B9E0FF"));
    private double _gridY;
    private (double X, double Y, double Z)[] _vertices = [];
    private (double X, double Y, double Depth)[] _projected = [];
    private int[][] _faces = [];
    private int[] _faceColors = [];
    private WriteableBitmap? _frame;
    private int[] _pixels = [];
    private float[] _depth = [];
    private ViewProjection _renderedView;
    private Vector _pan;
    private Point? _drag;
    private (double X, double Y, double Z) _orbitPivot;
    private double _yaw = -.35, _pitch = .57, _zoom = 1;
    private bool _wireframe;

    private ViewProjection CurrentView => new(
        new Point(Bounds.Width / 2 + _pan.X, Bounds.Height / 2 + _pan.Y),
        Math.Min(Bounds.Width, Bounds.Height) * .22 * _zoom,
        Math.Cos(_yaw), Math.Sin(_yaw), Math.Cos(_pitch), Math.Sin(_pitch));

    private readonly record struct ViewProjection(Point Center, double Unit, double Ca, double Sa, double Cp, double Sp)
    {
        public (Point Position, double Depth) Project(double x, double y, double z)
        {
            double u = x * Ca - z * Sa, v = x * Sa + z * Ca;
            return (Center + new Vector(u, v * Sp - y * Cp) * Unit, v * Cp + y * Sp);
        }

        public (double X, double Y, double Z) Unproject(Point point, double depth)
        {
            Vector offset = (point - Center) / Unit;
            double v = offset.Y * Sp + depth * Cp;
            return (offset.X * Ca + v * Sa, depth * Sp - offset.Y * Cp, v * Ca - offset.X * Sa);
        }
    }

    public void Clear()
    {
        _gridY = 0;
        _vertices = [];
        _projected = [];
        _frame?.Dispose();
        _frame = null;
        _pixels = [];
        _depth = [];
        _faces = [];
        _faceColors = [];
        _renderedView = default;
        InvalidateVisual();
    }

    public void LoadMesh(MeshGeometry mesh)
    {
        var minimum = new[] { double.MaxValue, double.MaxValue, double.MaxValue };
        var maximum = new[] { double.MinValue, double.MinValue, double.MinValue };
        foreach (var vertex in mesh.Vertices)
        for (int axis = 0; axis < 3; axis++)
        {
            if (!double.IsFinite(vertex[axis])) throw new InvalidDataException(UiLanguage.Pick("模型包含无效坐标", "Invalid mesh coordinates"));
            minimum[axis] = Math.Min(minimum[axis], vertex[axis]);
            maximum[axis] = Math.Max(maximum[axis], vertex[axis]);
        }
        double extent = Math.Max(maximum[0] - minimum[0], Math.Max(maximum[1] - minimum[1], maximum[2] - minimum[2]));
        if (extent <= 0) throw new InvalidDataException(UiLanguage.Pick("模型范围为空", "Empty mesh bounds"));
        var centerX = (minimum[0] + maximum[0]) / 2;
        var centerY = (minimum[1] + maximum[1]) / 2;
        var centerZ = (minimum[2] + maximum[2]) / 2;
        double scale = 3 / extent;
        _vertices = new (double, double, double)[mesh.Vertices.Length];
        _projected = new (double, double, double)[_vertices.Length];
        for (int i = 0; i < _vertices.Length; i++)
        {
            var v = mesh.Vertices[i];
            _vertices[i] = ((v[0] - centerX) * scale, (v[1] - centerY) * scale, (v[2] - centerZ) * scale);
        }
        _faces = mesh.Faces.Where(f => f.Length == 3 && (uint)f[0] < _vertices.Length &&
            (uint)f[1] < _vertices.Length && (uint)f[2] < _vertices.Length).ToArray();
        _gridY = _faces.Length == 0 ? 0 : double.PositiveInfinity;
        var colors = mesh.Colors;
        _faceColors = colors?.Length == _vertices.Length ? new int[_faces.Length] : [];
        for (int i = 0; i < _faces.Length; i++)
        {
            var face = _faces[i];
            foreach (int index in face) _gridY = Math.Min(_gridY, _vertices[index].Y);
            if (_faceColors.Length == 0) continue;
            byte Channel(int c) => (byte)Math.Clamp(
                (colors![face[0]][c] + colors[face[1]][c] + colors[face[2]][c]) / 3 * 255, 0, 255);
            _faceColors[i] = PackColor(Channel(0), Channel(1), Channel(2));
        }
        Reset();
    }

    public void SetWireframe(bool enabled)
    {
        _wireframe = enabled;
        InvalidateVisual();
    }

    public void Reset()
    {
        _yaw = -.35;
        _pitch = .57;
        _zoom = 1;
        _pan = default;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        double width = Bounds.Width, height = Bounds.Height;
        if (width <= 0 || height <= 0) return;
        using var clip = context.PushClip(new Rect(Bounds.Size));
        context.DrawRectangle(BackgroundBrush, null, new Rect(Bounds.Size));
        var view = CurrentView;
        if (Math.Abs(view.Sp) < 1e-8)
        {
            // Edge-on, all grid lines collapse onto the same baseline.
            double radius = 6 * (Math.Abs(view.Ca) + Math.Abs(view.Sa));
            double y = view.Project(0, _gridY, 0).Position.Y;
            context.DrawLine(GridPen, new Point(view.Center.X - radius * view.Unit, y),
                new Point(view.Center.X + radius * view.Unit, y));
        }
        else
        {
            for (int i = -6; i <= 6; i++)
            {
                context.DrawLine(GridPen, view.Project(i, _gridY, -6).Position, view.Project(i, _gridY, 6).Position);
                context.DrawLine(GridPen, view.Project(-6, _gridY, i).Position, view.Project(6, _gridY, i).Position);
            }
        }
        if (_faces.Length == 0) return;
        double resolution = Math.Min(1, 1600 / Math.Max(width, height));
        int pixelWidth = Math.Max(1, (int)Math.Ceiling(width * resolution));
        int pixelHeight = Math.Max(1, (int)Math.Ceiling(height * resolution));
        var size = new PixelSize(pixelWidth, pixelHeight);
        if (_pixels.Length != pixelWidth * pixelHeight)
        {
            _pixels = new int[pixelWidth * pixelHeight];
            _depth = new float[_pixels.Length];
        }
        Array.Clear(_pixels);
        Array.Fill(_depth, float.NegativeInfinity);
        double sx = pixelWidth / width, sy = pixelHeight / height;
        for (int i = 0; i < _vertices.Length; i++)
        {
            var v = _vertices[i];
            var (point, depth) = view.Project(v.X, v.Y, v.Z);
            _projected[i] = (point.X * sx, point.Y * sy, depth);
        }
        for (int index = 0; index < _faces.Length; index++)
        {
            var face = _faces[index];
            var a = _projected[face[0]];
            var b = _projected[face[1]];
            var c = _projected[face[2]];
            double bx = b.X - a.X, by = b.Y - a.Y;
            double cx = c.X - a.X, cy = c.Y - a.Y;
            double area = bx * cy - by * cx;
            if (Math.Abs(area) < 1e-8) continue;
            int left = Math.Max(0, (int)Math.Floor(Math.Min(a.X, Math.Min(b.X, c.X))));
            int top = Math.Max(0, (int)Math.Floor(Math.Min(a.Y, Math.Min(b.Y, c.Y))));
            int right = Math.Min(pixelWidth - 1, (int)Math.Ceiling(Math.Max(a.X, Math.Max(b.X, c.X))));
            int bottom = Math.Min(pixelHeight - 1, (int)Math.Ceiling(Math.Max(a.Y, Math.Max(b.Y, c.Y))));
            if (left > right || top > bottom) continue;
            int shade = (int)(24 * Math.Abs(by) / Math.Max(1e-8, Math.Abs(bx) + Math.Abs(by)));
            int fill = _faceColors.Length != 0 ? _faceColors[index] : PackColor(88 + shade, 120 + shade, 145 + shade);
            double invArea = 1 / area;
            double edgeA = _wireframe ? Math.Sqrt((cx - bx) * (cx - bx) + (cy - by) * (cy - by)) * Math.Abs(invArea) : 0;
            double edgeB = _wireframe ? Math.Sqrt(cx * cx + cy * cy) * Math.Abs(invArea) : 0;
            double edgeC = _wireframe ? Math.Sqrt(bx * bx + by * by) * Math.Abs(invArea) : 0;
            for (int y = top; y <= bottom; y++)
            for (int x = left; x <= right; x++)
            {
                double dx = x + .5 - a.X, dy = y + .5 - a.Y;
                double u = (dx * cy - dy * cx) * invArea;
                double v = (bx * dy - by * dx) * invArea;
                double w = 1 - u - v;
                if (u < -1e-8 || v < -1e-8 || w < -1e-8) continue;
                float depth = (float)(w * a.Depth + u * b.Depth + v * c.Depth);
                int pixel = y * pixelWidth + x;
                if (depth <= _depth[pixel]) continue;
                _depth[pixel] = depth;
                _pixels[pixel] = !_wireframe ? fill
                    : w <= edgeA || u <= edgeB || v <= edgeC ? PackColor(188, 229, 255) : 0;
            }
        }
        // A new image for each rendered frame ensures the compositor updates the texture.
        var frame = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var buffer = frame.Lock())
        {
            for (int y = 0; y < pixelHeight; y++)
                Marshal.Copy(_pixels, y * pixelWidth, IntPtr.Add(buffer.Address, y * buffer.RowBytes), pixelWidth);
        }
        _frame?.Dispose();
        _frame = frame;
        _renderedView = view;
        context.DrawImage(frame, new Rect(Bounds.Size));
    }

    private static int PackColor(int r, int g, int b) => unchecked((int)0xff000000) | (r << 16) | (g << 8) | b;

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _frame?.Dispose();
        _frame = null;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_vertices.Length == 0) return;
        Focus();
        if (!e.GetCurrentPoint(this).Properties.IsMiddleButtonPressed) return;
        e.Handled = true;
        var position = e.GetPosition(this);
        var view = _renderedView.Unit > 0 ? _renderedView : CurrentView;
        float depth = 0;
        if (_frame is { } frame && _renderedView.Unit > 0 && new Rect(Bounds.Size).Contains(position))
        {
            int x = Math.Min(frame.PixelSize.Width - 1, (int)(position.X * frame.PixelSize.Width / Bounds.Width));
            int y = Math.Min(frame.PixelSize.Height - 1, (int)(position.Y * frame.PixelSize.Height / Bounds.Height));
            float picked = _depth[y * frame.PixelSize.Width + x];
            if (float.IsFinite(picked)) depth = picked;
        }
        _orbitPivot = view.Unproject(position, depth);
        _drag = position;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_drag is not Point previous) return;
        Point next = e.GetPosition(this);
        if ((e.KeyModifiers & KeyModifiers.Shift) != 0)
            _pan += next - previous;
        else
        {
            var (x, y, z) = _orbitPivot;
            Point anchor = CurrentView.Project(x, y, z).Position;
            _yaw -= (next.X - previous.X) * .012;
            _pitch = Math.Clamp(_pitch + (next.Y - previous.Y) * .009, -Math.PI / 2, Math.PI / 2);
            _pan += anchor - CurrentView.Project(x, y, z).Position;
        }
        _drag = next;
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag is null || e.GetCurrentPoint(this).Properties.IsMiddleButtonPressed) return;
        _drag = null;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _drag = null;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_vertices.Length == 0) return;
        switch (e.Key)
        {
            case Key.NumPad1: (_yaw, _pitch) = (0, 0); break;
            case Key.NumPad3: (_yaw, _pitch) = (Math.PI / 2, 0); break;
            case Key.NumPad7: (_yaw, _pitch) = (0, Math.PI / 2); break;
            case Key.Decimal:
            case Key.Home:
                _pan = default;
                _zoom = 1;
                break;
            default: return;
        }
        InvalidateVisual();
        e.Handled = true;
    }
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (_vertices.Length == 0) return;
        double nextZoom = Math.Clamp(_zoom * Math.Exp(e.Delta.Y * .12), .2, 8);
        _pan += (e.GetPosition(this) - CurrentView.Center) * (1 - nextZoom / _zoom);
        _zoom = nextZoom;
        InvalidateVisual();
        e.Handled = true;
    }
}
