namespace DeskNest;

internal sealed class Palette
{
    static readonly Palette Dark = new(true);
    static readonly Palette Light = new(false);
    public static Palette ForTheme(bool dark) => dark ? Dark : Light;
    readonly ControlTemplate buttonTemplate;
    readonly ControlTemplate glassButtonTemplate;
    readonly ControlTemplate inputTemplate;
    static readonly FontFamily SymbolFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    public SolidColorBrush Background { get; }
    public SolidColorBrush Surface { get; }
    public SolidColorBrush Text { get; }
    public SolidColorBrush Muted { get; }
    public SolidColorBrush Outline { get; }
    public SolidColorBrush Hover { get; }
    public SolidColorBrush Accent { get; }
    public SolidColorBrush AccentFill { get; }

    Palette(bool dark)
    {
        Background = Brush(dark ? "#151A24" : "#F3F6FA");
        Surface = Brush(dark ? "#202837" : "#FFFFFF");
        Text = Brush(dark ? "#F4F7FC" : "#192538");
        Muted = Brush(dark ? "#AEBBCD" : "#526478");
        Outline = Brush(dark ? "#374458" : "#D5DEE8");
        Hover = Brush(dark ? "#3C4C63" : "#DFE9F4");
        Accent = Brush(dark ? "#B9D9FF" : "#204F82");
        AccentFill = Brush(dark ? "#304760" : "#E0EEFE");
        buttonTemplate = CreateButtonTemplate(Hover);
        glassButtonTemplate = CreateButtonTemplate(Brush(dark ? "#28FFFFFF" : "#A6FFFFFF"));
        inputTemplate = CreateInputTemplate();
    }

    public Button Button(object content, string tip, bool emphasized = false, bool glass = false)
    {
        var button = new Button
        {
            Content = content, ToolTip = tip, Foreground = emphasized ? Accent : Text,
            Background = emphasized ? AccentFill : Brushes.Transparent,
            Padding = new Thickness(7, 4, 7, 4), MinHeight = 25, Cursor = Cursors.Hand,
            HorizontalContentAlignment = HorizontalAlignment.Center, Template = glass ? glassButtonTemplate : buttonTemplate
        };
        System.Windows.Automation.AutomationProperties.SetName(button, tip);
        return button;
    }

    public TextBlock Symbol(string glyph, double size = 14, Brush? color = null) => new()
    {
        Text = glyph, FontFamily = SymbolFont, FontSize = size, Foreground = color ?? Text,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };

    public Button IconButton(string glyph, string tip)
    {
        var button = Button(Symbol(glyph), tip);
        button.Width = 25;
        button.Height = 24;
        button.MinHeight = 24;
        button.Padding = new Thickness(0);
        return button;
    }

    ControlTemplate CreateButtonTemplate(Brush hoverBrush)
    {
        var frame = new FrameworkElementFactory(typeof(Border), "Frame");
        frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        frame.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        frame.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
        frame.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        frame.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        frame.AppendChild(presenter);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = frame };
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, hoverBrush, "Frame"));
        template.Triggers.Add(hover);
        var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
        focus.Setters.Add(new Setter(Border.BorderBrushProperty, Accent, "Frame"));
        template.Triggers.Add(focus);
        var pressed = new Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(Border.BorderBrushProperty, Accent, "Frame"));
        template.Triggers.Add(pressed);
        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, .42, "Frame"));
        template.Triggers.Add(disabled);
        return template;
    }

    public TextBox TextBox(string value) => new()
    {
        Text = value, Background = Surface, Foreground = Text, CaretBrush = Text, SelectionBrush = Accent,
        BorderBrush = Outline, BorderThickness = new Thickness(1), MinHeight = 32,
        Padding = new Thickness(8, 4, 8, 4), VerticalContentAlignment = VerticalAlignment.Center,
        Template = inputTemplate
    };

    ControlTemplate CreateInputTemplate()
    {
        var frame = new FrameworkElementFactory(typeof(Border), "Frame");
        frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        frame.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        frame.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        frame.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        frame.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        frame.AppendChild(new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost"));
        var template = new ControlTemplate(typeof(TextBox)) { VisualTree = frame };
        var focus = new Trigger { Property = UIElement.IsKeyboardFocusWithinProperty, Value = true };
        focus.Setters.Add(new Setter(Border.BorderBrushProperty, Accent, "Frame"));
        template.Triggers.Add(focus);
        return template;
    }

    public static Brush GlassSurface(bool dark, double opacity = .60, Color? tint = null)
    {
        var baseColor = tint ?? (dark ? Color.FromRgb(18, 18, 18) : Color.FromRgb(249, 249, 249));
        baseColor.A = (byte)Math.Round(255 * opacity);
        var shade = baseColor;
        shade.A = (byte)Math.Round(255 * Math.Min(1, opacity + .08));
        var bounds = new RectangleGeometry(new Rect(0, 0, 1, 1));
        var layers = new DrawingGroup();
        layers.Children.Add(new GeometryDrawing(new LinearGradientBrush(baseColor, shade, 70), null, bounds));
        layers.Children.Add(new GeometryDrawing(new RadialGradientBrush(
            Brush(dark ? "#38FFFFFF" : "#80FFFFFF").Color, Colors.Transparent)
        {
            Center = new Point(.22, .02), GradientOrigin = new Point(.22, .02), RadiusX = .86, RadiusY = .82
        }, null, bounds));
        var brush = new DrawingBrush(layers);
        brush.Freeze();
        return brush;
    }

    public static Brush GlassEdge(bool dark) => new LinearGradientBrush(
        Brush(dark ? "#86FFFFFF" : "#FFFFFFFF").Color, Brush(dark ? "#29FFFFFF" : "#50606060").Color, 65);

    public static SolidColorBrush Brush(string color) => Brush((Color)ColorConverter.ConvertFromString(color));
    public static SolidColorBrush Brush(Color color)
    {
        var result = new SolidColorBrush(color);
        result.Freeze();
        return result;
    }
}

