namespace Markwardt.AutoRemote.Client;

/// <summary>
/// Shows the picture of an image file, fitted to the room it has until it is zoomed: the wheel with Ctrl, two fingers, a double click or tap and <see cref="ZoomIn" /> and its likes change the size, and an enlarged picture is moved by dragging. Animations play, and a checkerboard shows where the picture is transparent. Under it a line says its size and how large it is shown.
/// </summary>
internal sealed class ImageView : ContentControl
{
    static ImageView() => FileProperty.Changed.AddClassHandler<ImageView>((view, _) => view.Load());

    /// <summary>
    /// Identifies the <see cref="File" /> property.
    /// </summary>
    public static readonly StyledProperty<FileContent?> FileProperty = AvaloniaProperty.Register<ImageView, FileContent?>(nameof(File));

    /// <summary>
    /// Initializes a new instance of the <see cref="ImageView" /> class.
    /// </summary>
    public ImageView()
    {
        picture = new Image { Stretch = Stretch.Fill };
        surface = new Border { Name = "ImageSurface", Child = picture, Background = Checkerboard(), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
        stage = new Panel { Name = "ImageStage", Background = Brushes.Transparent, Children = { surface } };
        scroller = new ScrollViewer { Name = "ImageScroller", HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Content = stage };
        problem = new TextBlock { Name = "ImageProblem", Classes = { "error" }, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
        info = new TextBlock { Name = "ImageInfo", Classes = { "muted" }, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
        Grid grid = new() { RowDefinitions = new RowDefinitions("*,Auto") };
        room = new Panel { Name = "ImageRoom", Children = { scroller, problem } };
        Grid.SetRow(info, 1);
        grid.Children.Add(room);
        grid.Children.Add(info);
        Content = grid;
        animation = new Avalonia.Threading.DispatcherTimer();
        animation.Tick += (_, _) => Advance();

        scroller.SizeChanged += (_, _) => Resize();
        stage.DoubleTapped += (_, args) => ToggleActualSize(args.GetPosition(scroller));
        stage.PointerWheelChanged += OnWheel;
        stage.PointerPressed += OnPressed;
        stage.PointerMoved += OnMoved;
        stage.PointerReleased += (_, args) => Release(args.Pointer);
        stage.PointerCaptureLost += (_, _) => dragFrom = null;

        // The pinch is measured against what stays put: against the picture, which moves and grows under the fingers as it zooms, its scale would jump about.
        room.GestureRecognizers.Add(new Avalonia.Input.PinchGestureRecognizer());
        room.AddHandler(PinchEvent, OnPinch);
        room.AddHandler(PinchEndedEvent, (_, _) => pinchFrom = null);
    }

    private readonly IImageDecoder decoder = new ImageDecoder();

    private readonly double step = 1.25;

    private readonly double smallestZoom = 0.1;

    private readonly double largestZoom = 16;

    private readonly Image picture;

    private readonly Border surface;

    private readonly Panel stage;

    private readonly Panel room;

    private readonly ScrollViewer scroller;

    private readonly TextBlock problem;

    private readonly TextBlock info;

    private readonly Avalonia.Threading.DispatcherTimer animation;

    private IDecodedImage? image;

    private Avalonia.Media.Imaging.WriteableBitmap? bitmap;

    private string? path;

    // Null while the picture is fitted.
    private double? chosen;

    private int request;

    private int shown;

    private int played;

    private Avalonia.Point? dragFrom;

    private Vector offsetFrom;

    private double? pinchFrom;

    /// <summary>
    /// Gets or sets the image file to show, or <see langword="null" /> for none. Another version of the same file keeps the size and place it is shown at.
    /// </summary>
    public FileContent? File
    {
        get => GetValue(FileProperty);
        set => SetValue(FileProperty, value);
    }

    /// <summary>
    /// Gets how large the picture is shown, where 1 gives each of its pixels one unit of the screen.
    /// </summary>
    internal double Zoom => chosen ?? FitZoom();

    /// <summary>
    /// Gets a value indicating whether the picture is fitted to the room, which never enlarges it.
    /// </summary>
    internal bool IsFitted => chosen is null;

    /// <summary>
    /// Gets the frame of an animation that shows.
    /// </summary>
    internal int ShownFrame => shown;

    /// <summary>
    /// Enlarges the picture a step, around the middle of what shows.
    /// </summary>
    public void ZoomIn() => ZoomTo(Zoom * step, Middle());

    /// <summary>
    /// Shrinks the picture a step, around the middle of what shows.
    /// </summary>
    public void ZoomOut() => ZoomTo(Zoom / step, Middle());

    /// <summary>
    /// Shows the picture at its own size, or fits it again when that is how it shows.
    /// </summary>
    public void ToggleActualSize() => ToggleActualSize(Middle());

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs args)
    {
        base.OnAttachedToVisualTree(args);

        if (image is { Durations.Count: > 1 })
        {
            animation.Start();
        }
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs args)
    {
        animation.Stop();
        base.OnDetachedFromVisualTree(args);
    }

    private Avalonia.Point Middle() => new(scroller.Bounds.Width / 2, scroller.Bounds.Height / 2);

    private void ToggleActualSize(Avalonia.Point at)
    {
        if (chosen == 1)
        {
            chosen = null;
            Resize();
            scroller.Offset = default;
        }
        else
        {
            ZoomTo(1, at);
        }
    }

    private double FitZoom() => image is null || scroller.Bounds.Width < 1 || scroller.Bounds.Height < 1 ? 1 : Math.Min(1, Math.Min(scroller.Bounds.Width / image.Width, scroller.Bounds.Height / image.Height));

    // The point of the picture under the given point of the view stays there, as far as the picture can be scrolled.
    private void ZoomTo(double wanted, Avalonia.Point at)
    {
        if (image is null)
        {
            return;
        }

        // Two changes can follow each other before anything is laid out, as with the two fingers of a pinch.
        UpdateLayout();
        double before = Zoom;
        double fit = FitZoom();
        Avalonia.Point? origin = surface.TranslatePoint(default, scroller);
        chosen = Math.Clamp(wanted, Math.Min(fit, smallestZoom), Math.Max(fit, largestZoom));
        Resize();
        UpdateLayout();

        if (origin is { } was && surface.TranslatePoint(default, scroller) is { } now)
        {
            Avalonia.Point under = (at - was) / before;
            Avalonia.Point drift = now + under * Zoom - at;
            scroller.Offset = new Vector(Math.Max(0, scroller.Offset.X + drift.X), Math.Max(0, scroller.Offset.Y + drift.Y));
        }
    }

    private void Resize()
    {
        if (image is null)
        {
            return;
        }

        double zoom = Zoom;
        surface.Width = Math.Max(1, Math.Floor(image.Width * zoom));
        surface.Height = Math.Max(1, Math.Floor(image.Height * zoom));
        bool drawing = File?.Image?.MediaType == "image/svg+xml";

        // Enlarged pixels stay sharp squares, as small icons and pixel art want.
        RenderOptions.SetBitmapInterpolationMode(picture, !drawing && zoom >= 2 ? Avalonia.Media.Imaging.BitmapInterpolationMode.None : Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
        info.Text = string.Create(CultureInfo.InvariantCulture, $"{image.Width} × {image.Height} · {Weight(File?.Image?.Size ?? 0)} · {Math.Round(zoom * 100)}%");
    }

    private string Weight(long bytes) => bytes < 1024 ? string.Create(CultureInfo.InvariantCulture, $"{bytes} B") : bytes < 1024 * 1024 ? string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:0} KB") : string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024):0.0} MB");

    private async void Load()
    {
        int wanted = ++request;

        if (File is not { Image: { Data: { } data } file } content)
        {
            Clear();
            path = null;
            return;
        }

        if (content.Path != path)
        {
            Clear();
            path = content.Path;
            chosen = null;
        }

        IDecodedImage decoded;

        try
        {
            // A large picture takes a while, which the screen does not wait for.
            decoded = await Task.Run(() =>
            {
                IDecodedImage result = decoder.Decode(data, file.MediaType);

                try
                {
                    result.Frame(0);
                }
                catch (InvalidDataException)
                {
                    result.Dispose();
                    throw;
                }

                return result;
            });
        }
        catch (InvalidDataException exception)
        {
            if (wanted == request)
            {
                Clear();
                problem.Text = $"The image cannot be shown. {exception.Message}";
                problem.IsVisible = true;
                info.Text = Weight(file.Size);
            }

            return;
        }

        if (wanted != request)
        {
            decoded.Dispose();
            return;
        }

        bool isNew = image is null;
        animation.Stop();
        image?.Dispose();
        image = decoded;
        shown = 0;
        played = 0;
        problem.IsVisible = false;
        Draw(decoded.Frame(0));
        surface.IsVisible = true;
        Resize();

        if (isNew)
        {
            scroller.Offset = default;
        }

        if (decoded.Durations.Count > 1)
        {
            animation.Interval = decoded.Durations[0];
            animation.Start();
        }
    }

    private void Clear()
    {
        animation.Stop();
        picture.Source = null;
        bitmap?.Dispose();
        bitmap = null;
        image?.Dispose();
        image = null;
        shown = 0;
        surface.IsVisible = false;
        problem.IsVisible = false;
        info.Text = string.Empty;
    }

    private void Advance()
    {
        if (image is null || !IsEffectivelyVisible)
        {
            return;
        }

        int next = (shown + 1) % image.Durations.Count;

        if (next == 0 && image.Plays > 0 && ++played >= image.Plays)
        {
            animation.Stop();
            return;
        }

        try
        {
            Draw(image.Frame(next));
        }
        catch (InvalidDataException)
        {
            // What shows stays.
            animation.Stop();
            return;
        }

        shown = next;
        animation.Interval = image.Durations[next];
    }

    private void Draw(SkiaSharp.SKBitmap frame)
    {
        PixelSize size = new(frame.Width, frame.Height);

        if (bitmap is null || bitmap.PixelSize != size)
        {
            picture.Source = null;
            bitmap?.Dispose();
            bitmap = new Avalonia.Media.Imaging.WriteableBitmap(size, new Vector(96, 96), Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul);
        }

        using (Avalonia.Platform.ILockedFramebuffer buffer = bitmap.Lock())
        {
            ReadOnlySpan<byte> pixels = frame.GetPixelSpan();
            byte[] row = new byte[Math.Min(frame.Width * 4, buffer.RowBytes)];

            for (int y = 0; y < Math.Min(frame.Height, buffer.Size.Height); y++)
            {
                pixels.Slice(y * frame.RowBytes, row.Length).CopyTo(row);
                Marshal.Copy(row, 0, buffer.Address + y * buffer.RowBytes, row.Length);
            }
        }

        picture.Source = bitmap;
        picture.InvalidateVisual();
    }

    private void OnWheel(object? sender, Avalonia.Input.PointerWheelEventArgs args)
    {
        if (args.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Control) && args.Delta.Y != 0)
        {
            ZoomTo(args.Delta.Y > 0 ? Zoom * step : Zoom / step, args.GetPosition(scroller));
            args.Handled = true;
        }
    }

    // A finger scrolls by itself; a mouse moves the picture by dragging it.
    private void OnPressed(object? sender, Avalonia.Input.PointerPressedEventArgs args)
    {
        if (args.Pointer.Type == Avalonia.Input.PointerType.Mouse && args.GetCurrentPoint(stage).Properties.IsLeftButtonPressed && (scroller.Extent.Width > scroller.Viewport.Width + 0.5 || scroller.Extent.Height > scroller.Viewport.Height + 0.5))
        {
            dragFrom = args.GetPosition(scroller);
            offsetFrom = scroller.Offset;
            args.Pointer.Capture(stage);
        }
    }

    private void OnMoved(object? sender, Avalonia.Input.PointerEventArgs args)
    {
        if (dragFrom is { } from)
        {
            Avalonia.Point moved = args.GetPosition(scroller) - from;
            scroller.Offset = new Vector(Math.Max(0, offsetFrom.X - moved.X), Math.Max(0, offsetFrom.Y - moved.Y));
        }
    }

    private void Release(Avalonia.Input.IPointer pointer)
    {
        if (dragFrom is not null)
        {
            dragFrom = null;
            pointer.Capture(null);
        }
    }

    // The scale of a pinch counts from where the two fingers started.
    private void OnPinch(object? sender, Avalonia.Input.PinchEventArgs args)
    {
        pinchFrom ??= Zoom;

        if (room.TranslatePoint(args.ScaleOrigin, scroller) is { } at)
        {
            ZoomTo(pinchFrom.Value * args.Scale, at);
        }

        args.Handled = true;
    }

    private IBrush Checkerboard()
    {
        GeometryDrawing light = new() { Brush = new SolidColorBrush(Color.Parse("#848484")), Geometry = new RectangleGeometry(new Rect(0, 0, 16, 16)) };
        GeometryGroup squares = new() { Children = { new RectangleGeometry(new Rect(0, 0, 8, 8)), new RectangleGeometry(new Rect(8, 8, 8, 8)) } };
        DrawingGroup tile = new() { Children = { light, new GeometryDrawing { Brush = new SolidColorBrush(Color.Parse("#6E6E6E")), Geometry = squares } } };
        return new DrawingBrush(tile) { TileMode = TileMode.Tile, DestinationRect = new RelativeRect(0, 0, 16, 16, RelativeUnit.Absolute) };
    }
}
