using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Filee.App.Services;
using Filee.App.ViewModels.Pages;
using SkiaSharp;

namespace Filee.App.Controls;

public sealed class MaskingCanvas : Control
{
    private MaskingPageViewModel? _model;
    private IPointer? _pointer;
    private readonly List<SKPoint> _points = [];
    private MaskRegion? _moving;
    private MaskRegion? _outline;
    private SKPoint _start;
    private bool _resize;

    public MaskingCanvas()
    {
        FlowDirection = FlowDirection.LeftToRight;
        Cursor = new Cursor(StandardCursorType.Cross);
        AttachedToVisualTree += (_, _) => SetModel(DataContext as MaskingPageViewModel);
        DataContextChanged += (_, _) => SetModel(DataContext as MaskingPageViewModel);
        DetachedFromVisualTree += (_, _) => SetModel(null);
    }

    private void SetModel(MaskingPageViewModel? model)
    {
        if (ReferenceEquals(_model, model))
            return;
        CancelGesture();
        if (_model is not null)
            _model.CanvasChanged -= InvalidateVisual;
        _model = model;
        if (_model is not null)
            _model.CanvasChanged += InvalidateVisual;
        InvalidateVisual();
    }

    internal Rect ImageBounds
    {
        get
        {
            if (_model is not { Width: > 0, Height: > 0 } model || Bounds.Width <= 0 || Bounds.Height <= 0)
                return default;
            var scale = Math.Min(Bounds.Width / model.Width, Bounds.Height / model.Height);
            var size = new Size(model.Width * scale, model.Height * scale);
            return new Rect((Bounds.Width - size.Width) / 2, (Bounds.Height - size.Height) / 2, size.Width, size.Height);
        }
    }

    public override void Render(DrawingContext context)
    {
        var image = ImageBounds;
        context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
        if (_model is not { Preview: { } bitmap } model || image.Width <= 0)
            return;
        using var clip = context.PushClip(image);
        context.DrawRectangle(Brushes.Gray, null, image);
        context.DrawImage(bitmap, new Rect(bitmap.Size), image);
        if (_outline is { } draft)
        {
            if (draft.Tool == MaskTool.Scribble && _moving is null)
            {
                var pen = new Pen(new SolidColorBrush(Color.FromRgb(draft.Color.Red, draft.Color.Green, draft.Color.Blue)),
                    Math.Max(1, draft.StrokeWidth * image.Width / model.Width), lineCap: PenLineCap.Round);
                for (var i = 1; i < draft.Points.Length; i++)
                    context.DrawLine(pen, Display(draft.Points[i - 1], image), Display(draft.Points[i], image));
            }
            else
                DrawOutline(context, Map(draft.Bounds, image), handle: false);
        }
        else if (model.HasSelection)
        {
            var region = model.Regions[model.Selected];
            DrawOutline(context, Map(region.Bounds, image), region.Tool != MaskTool.Scribble);
        }
    }

    private static void DrawOutline(DrawingContext context, Rect rectangle, bool handle)
    {
        context.DrawRectangle(null, new Pen(Brushes.Black, 3), rectangle);
        context.DrawRectangle(null, new Pen(Brushes.White, 1, new DashStyle([4, 3], 0)), rectangle);
        if (handle)
            context.DrawRectangle(Brushes.White, new Pen(Brushes.Black), new Rect(rectangle.Right - 7, rectangle.Bottom - 7, 7, 7));
    }

    private Rect Map(SKRect rect, Rect image) => new(Display(new SKPoint(rect.Left, rect.Top), image),
        Display(new SKPoint(rect.Right, rect.Bottom), image));

    private Point Display(SKPoint point, Rect image) => new(image.X + point.X * image.Width / _model!.Width,
        image.Y + point.Y * image.Height / _model.Height);

    private SKPoint Pixel(Point point, Rect image) => new(
        (float)Math.Clamp((point.X - image.X) / image.Width * _model!.Width, 0, _model.Width),
        (float)Math.Clamp((point.Y - image.Y) / image.Height * _model.Height, 0, _model.Height));

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var image = ImageBounds;
        var point = e.GetPosition(this);
        if (_pointer is not null || _model is not { CanEdit: true } model || !image.Contains(point) ||
            !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        _start = Pixel(point, image);
        if (model.SelectMode)
        {
            for (var i = model.Regions.Count - 1; i >= 0; i--)
            {
                var region = model.Regions[i];
                var bounds = Map(region.Bounds, image);
                if (!bounds.Inflate(4).Contains(point))
                    continue;
                _resize = model.Selected == i && region.Tool != MaskTool.Scribble &&
                    Math.Abs(bounds.Right - point.X) <= 9 && Math.Abs(bounds.Bottom - point.Y) <= 9;
                model.Selected = i;
                _moving = region;
                break;
            }
            if (_moving is null)
            {
                model.Selected = -1;
                return;
            }
        }
        else
        {
            model.Selected = -1;
            _points.Add(_start);
        }
        _pointer = e.Pointer;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_pointer == e.Pointer)
            UpdateGesture(e.GetPosition(this));
    }

    private void UpdateGesture(Point point)
    {
        if (_model is not { CanEdit: true } model || ImageBounds is not { Width: > 0, Height: > 0 } image)
            return;
        var pixel = Pixel(point, image);
        if (_moving is { } region)
        {
            var box = region.Bounds;
            if (_resize)
                _outline = region with { Points = [new(box.Left, box.Top), new(Math.Max(box.Left + 1, pixel.X), Math.Max(box.Top + 1, pixel.Y))] };
            else
            {
                var delta = pixel - _start;
                delta.X = ClampMove(delta.X, box.Left, box.Right, model.Width);
                delta.Y = ClampMove(delta.Y, box.Top, box.Bottom, model.Height);
                _outline = region.Move(delta);
            }
        }
        else
        {
            if (model.Tool == MaskTool.Scribble && _points.Count < 8192 && pixel != _points[^1])
                _points.Add(pixel);
            _outline = new(model.Tool, model.Tool == MaskTool.Scribble ? _points.ToArray() : [_start, pixel],
                model.Strength, new SKColor(model.Ink.R, model.Ink.G, model.Ink.B));
        }
        InvalidateVisual();
    }

    private static float ClampMove(float offset, float start, float end, int length) =>
        Math.Clamp(offset, Math.Min(0, -start), Math.Max(0, length - end));

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_pointer != e.Pointer)
            return;
        UpdateGesture(e.GetPosition(this));
        if (_outline is { } region)
        {
            if (_moving is null)
                _model?.Add(region.Points);
            else
                _model?.MoveOrResize(region);
        }
        CancelGesture();
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_pointer == e.Pointer)
            CancelGesture();
    }

    private void CancelGesture()
    {
        var pointer = _pointer;
        _pointer = null;
        if (pointer?.Captured == this)
            pointer.Capture(null);
        _points.Clear();
        _moving = _outline = null;
        _resize = false;
        InvalidateVisual();
    }
}
