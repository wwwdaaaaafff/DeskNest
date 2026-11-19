using System.Windows.Media.Imaging;

namespace DeskNest;

internal sealed partial class UtilityWindow
{
    IReadOnlyList<string> PhotoPaths => widget.PhotoPaths ?? [];
    int photoIndex;
    string? loadedPhoto;
    BitmapSource? photoBitmap;

    Grid BuildPhotos()
    {
        surface.Padding = new Thickness(0);
        var card = new Grid();
        card.SizeChanged += (_, _) => card.Clip = new RectangleGeometry(new Rect(card.RenderSize), 21, 21);
        if (PhotoPaths.Count > 0)
        {
            var path = PhotoPaths[photoIndex];
            if (loadedPhoto != path)
            {
                loadedPhoto = path;
                photoBitmap = null;
                try
                {
                    using var stream = File.OpenRead(path);
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.DecodePixelWidth = 1100;
                    bitmap.StreamSource = stream;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    photoBitmap = bitmap;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException or NotSupportedException or ArgumentException)
                {
                    photoBitmap = null;
                }
            }
        }
        if (photoBitmap is null || PhotoPaths.Count == 0)
        {
            var empty = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            empty.Children.Add(palette.Symbol("\uEB9F", 34, palette.Accent));
            var hint = Label(PhotoPaths.Count == 0 ? "把喜欢的照片放在桌面" : "这张照片暂时无法打开", 13, centered: true, muted: true);
            hint.Margin = new Thickness(0, 10, 0, 8);
            empty.Children.Add(hint);
            var select = palette.Button("选照片", "选照片", emphasized: true);
            select.Click += (_, _) => SelectPhotos();
            empty.Children.Add(select);
            card.Children.Add(empty);
        }
        else
        {
            var image = new Image { Source = photoBitmap, Stretch = Stretch.UniformToFill, ClipToBounds = true };
            System.Windows.Automation.AutomationProperties.SetName(image, "相框照片");
            card.Children.Add(image);
        }
        if (PhotoPaths.Count > 0 && (PhotoPaths.Count > 1 || !string.IsNullOrEmpty(widget.PhotoCaption)))
        {
            var shade = new Grid
            {
                VerticalAlignment = VerticalAlignment.Bottom, MinHeight = 46,
                Background = new LinearGradientBrush(Colors.Transparent, Color.FromArgb(211, 0, 0, 0), 90)
            };
            var footer = new DockPanel { Margin = new Thickness(10, 12, 10, 7) };
            if (PhotoPaths.Count > 1)
            {
                var next = PhotoButton("\uE76C", "下一张照片", () => MovePhoto(1));
                DockPanel.SetDock(next, Dock.Right);
                footer.Children.Add(next);
                var previous = PhotoButton("\uE76B", "上一张照片", () => MovePhoto(-1));
                footer.Children.Add(previous);
            }
            var caption = Label(widget.PhotoCaption ?? $"{photoIndex + 1} / {PhotoPaths.Count}", 13, centered: true);
            caption.Foreground = Brushes.White;
            caption.FontWeight = FontWeights.SemiBold;
            footer.Children.Add(caption);
            shade.Children.Add(footer);
            card.Children.Add(shade);
        }
        return card;
    }

    Button PhotoButton(string glyph, string name, Action action)
    {
        var button = palette.Button(palette.Symbol(glyph, 13, Brushes.White), name);
        button.Background = Palette.Brush("#78313239");
        button.Click += (_, _) => action();
        return button;
    }

    void AddPhotoMenu(ContextMenu menu)
    {
        AddMenu(menu, "选择照片…", SelectPhotos);
        AddMenu(menu, "编辑相框文字…", () =>
        {
            var value = Dialogs.Text(this, app.State.Dark, "相框文字", "相框底部显示的文字", widget.PhotoCaption ?? "");
            if (value is not null) SavePhotoCaption(value);
        });
        if (widget.PhotoCaption is not null) AddMenu(menu, "清除相框文字", () => SavePhotoCaption(null));
        AddMenu(menu, widget.PhotoSlideshow ? "关闭自动轮播" : "开启自动轮播", () =>
        {
            widget.PhotoSlideshow = !widget.PhotoSlideshow;
            if (!app.Save()) widget.PhotoSlideshow = !widget.PhotoSlideshow;
            Refresh();
            UpdateTimer();
        });
    }

    void SavePhotoCaption(string? value)
    {
        var previous = widget.PhotoCaption;
        widget.PhotoCaption = value;
        if (app.Save()) Refresh();
        else widget.PhotoCaption = previous;
    }

    void SelectPhotos()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择相框照片", Multiselect = true,
            Filter = "照片|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff"
        };
        if (dialog.ShowDialog(this) == true) SetPhotoPaths(dialog.FileNames);
    }

    internal void SetPhotoPaths(IEnumerable<string> files)
    {
        var previous = widget.PhotoPaths;
        widget.PhotoPaths = files.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (!app.Save()) { widget.PhotoPaths = previous; return; }
        loadedPhoto = null;
        photoIndex = 0;
        Refresh();
        UpdateTimer();
    }

    void MovePhoto(int offset)
    {
        if (PhotoPaths.Count < 2) return;
        photoIndex = (photoIndex + offset + PhotoPaths.Count) % PhotoPaths.Count;
        Refresh();
    }
}
