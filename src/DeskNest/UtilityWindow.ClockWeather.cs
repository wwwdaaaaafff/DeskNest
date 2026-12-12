using System.Windows.Controls.Primitives;
using System.Windows.Shapes;

namespace DeskNest;

internal sealed partial class UtilityWindow
{
    TextBlock clockTime = null!;
    TextBlock clockDate = null!;
    void SetCard(Grid card, bool canMove)
    {
        if (canMove)
        {
            var grip = new Border
            {
                Background = GlassSheen, CornerRadius = new CornerRadius(7),
                Child = palette.Symbol("\uE7C2", 13, GlassInk), Width = 23, Height = 21,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Cursor = Cursors.SizeAll, ToolTip = "拖动小组件"
            };
            grip.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState != MouseButtonState.Pressed) return;
                var before = WindowsPlatform.Position(this);
                DragMove();
                if (WindowsPlatform.Position(this) != before) CommitScale(Width / CardWidth, moved: true);
            };
            card.Children.Add(grip);
            var marker = new FrameworkElementFactory(typeof(TextBlock));
            marker.SetValue(TextBlock.TextProperty, "◢");
            marker.SetValue(TextBlock.ForegroundProperty, GlassInk);
            var resize = new Thumb
            {
                Width = 21, Height = 21, HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom, Cursor = Cursors.SizeNWSE, ToolTip = "拖动缩放",
                Template = new ControlTemplate(typeof(Thumb)) { VisualTree = marker }
            };
            var start = new Point();
            double original = 1;
            resize.DragStarted += (_, _) =>
            {
                start = PointToScreen(Mouse.GetPosition(this));
                original = Width / CardWidth;
            };
            resize.DragDelta += (_, _) =>
            {
                var delta = PointToScreen(Mouse.GetPosition(this)) - start;
                double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
                double height = HeightFor(widget.Kind);
                double scale = Math.Clamp(original + (delta.X * CardWidth + delta.Y * height) /
                    (dpi * (CardWidth * CardWidth + height * height)), Math.Min(.75, original), 1.75);
                Width = CardWidth * scale;
                Height = height * scale;
            };
            resize.DragCompleted += (_, e) =>
            {
                if (e.Canceled) Reposition();
                else CommitScale(Width / CardWidth);
            };
            card.Children.Add(resize);
        }
        surface.Child = card;
    }

    void CommitScale(double scale, bool moved = false)
    {
        var previous = widget.DisplayPlacements;
        var (x, y) = WindowsPlatform.Position(this);
        widget.DisplayPlacements = app.Displays.Record(previous, x, y, CardWidth * scale,
            HeightFor(widget.Kind) * scale, automatic: !moved && app.UsesAutomaticPosition(widget));
        if (!app.Save()) widget.DisplayPlacements = previous;
        Refresh();
        app.RepositionUtilities();
    }

    Grid BuildClockFace()
    {
        var card = new Grid();
        var layout = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        clockTime = GlassLabel("", 61, centered: true);
        clockTime.FontFamily = DisplayDigits;
        clockTime.FontWeight = FontWeights.Bold;
        clockTime.LineHeight = 69;
        clockTime.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        System.Windows.Documents.Typography.SetNumeralAlignment(clockTime, FontNumeralAlignment.Tabular);
        clockDate = GlassLabel("", 13, centered: true, muted: true);
        layout.Children.Add(clockTime);
        layout.Children.Add(clockDate);
        card.Children.Add(layout);
        UpdateClock();
        return card;
    }

    void UpdateClock()
    {
        var now = DateTime.Now;
        clockTime.Text = now.ToString("HH  mm  ss", Chinese);
        clockDate.Text = now.ToString("M月d日  dddd", Chinese) + LunarDate(now.Date);
        System.Windows.Automation.AutomationProperties.SetName(clockTime, now.ToString("HH:mm:ss", Chinese));
    }

    Grid BuildWeatherCard()
    {
        var card = new Grid();
        weatherBody = new Grid { Margin = new Thickness(1, 3, 1, 0) };
        card.Children.Add(weatherBody);
        RenderWeatherCard();
        return card;
    }

    void RenderWeatherCard()
    {
        var body = weatherBody!;
        body.Children.Clear();
        var layout = new StackPanel();
        body.Children.Add(layout);
        var location = GlassLabel(widget.Location?.Name ?? "本地天气", 13);
        location.FontWeight = FontWeights.SemiBold;
        location.Margin = new Thickness(0, 0, 40, 0);
        layout.Children.Add(location);
        if (reading is not { } current)
        {
            var status = GlassLabel(widget.Location is null ? "选择城市以查看实时天气" :
                weatherUnavailable ? "暂时无法获取天气" : "正在获取天气…", 13, muted: true);
            status.Margin = new Thickness(0, 15, 0, 10);
            layout.Children.Add(status);
            if (widget.Location is null || weatherUnavailable)
            {
                var choose = palette.Button(widget.Location is null ? "选择城市" : "重新获取",
                    widget.Location is null ? "选择天气城市" : "重新获取天气");
                choose.Foreground = GlassInk;
                choose.Background = GlassSheen;
                choose.HorizontalAlignment = HorizontalAlignment.Left;
                choose.Click += (_, _) => { if (widget.Location is null) ChangeCity(); else _ = UpdateWeatherAsync(manual: true); };
                layout.Children.Add(choose);
            }
            return;
        }

        var now = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        var temperature = GlassLabel($"{current.Temperature:0}°", 42);
        temperature.FontWeight = FontWeights.Light;
        temperature.ToolTip = $"体感 {current.FeelsLike:0}°";
        now.Children.Add(temperature);
        var condition = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
        condition.Children.Add(WeatherIcon(current.Code, 27, 22));
        var summary = GlassLabel(current.Summary, 11);
        summary.TextAlignment = TextAlignment.Right;
        condition.Children.Add(summary);
        if (current.High is double high && current.Low is double low)
            condition.Children.Add(GlassLabel($"最高 {high:0}°   最低 {low:0}°", 11, muted: true));
        now.Children.Add(condition);
        layout.Children.Add(now);
        if (current.Hours.Count > 0)
        {
            var hourly = new UniformGrid { Rows = 1 };
            foreach (var hour in current.Hours)
            {
                var column = new StackPanel();
                column.Children.Add(GlassLabel(hour.Time.ToString("HH时", Chinese), 10, true, true));
                column.Children.Add(WeatherIcon(hour.Code, 24, 20));
                column.Children.Add(GlassLabel($"{hour.Temperature:0}°", 12, true));
                hourly.Children.Add(column);
            }
            layout.Children.Add(new Border { BorderBrush = GlassSheen, BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(0, 5, 0, 0), Child = hourly });
        }
        if (weatherUnavailable)
            layout.Children.Add(GlassLabel($"天气未更新 · {updated:HH:mm}", 9, muted: true));
    }

    Viewbox WeatherIcon(int code, double width, double height) => new()
    {
        Width = width, Height = height, Child = WeatherSymbol(code)
    };

    Canvas WeatherSymbol(int code)
    {
        var icon = new Canvas { Width = 61, Height = 54 };
        if (code is >= 0 and <= 2)
        {
            var sun = new Ellipse { Width = 25, Height = 25, Fill = GlassInk };
            Canvas.SetLeft(sun, code == 0 ? 18 : 27);
            Canvas.SetTop(sun, code == 0 ? 11 : 5);
            icon.Children.Add(sun);
            if (code == 0)
            {
                for (int i = 0; i < 8; i++)
                {
                    var line = new Line { X1 = 30.5, X2 = 30.5, Y1 = 4, Y2 = 0,
                        Stroke = sun.Fill, StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round,
                        StrokeEndLineCap = PenLineCap.Round, RenderTransform = new RotateTransform(i * 45, 30.5, 23.5) };
                    icon.Children.Add(line);
                }
                return icon;
            }
        }
        icon.Children.Add(new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M13,40 C1,40 0,22 13,20 C15,10 30,8 35,20 C47,17 57,23 55,31 Q54,40 45,40 Z"),
            Fill = GlassInk
        });
        string? details = code switch
        {
            >= 95 => "M29,35 L24,46 L30,46 L26,54 L39,43 L32,43 L37,35 Z",
            71 or 73 or 75 or 77 or 85 or 86 => "M17,45 L17,51 M14,48 L20,48 M34,45 L34,51 M31,48 L37,48",
            >= 51 => "M20,44 L16,51 M32,44 L28,51 M44,44 L40,51",
            45 or 48 => "M13,45 L47,45 M18,50 L42,50",
            _ => null
        };
        if (details is not null)
        {
            var color = GlassMuted;
            icon.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(details), Stroke = color, StrokeThickness = 2,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                Fill = code >= 95 ? color : null
            });
        }
        return icon;
    }
}
