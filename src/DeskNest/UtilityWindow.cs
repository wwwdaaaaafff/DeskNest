using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Threading;

namespace DeskNest;

internal sealed partial class UtilityWindow : Window
{
    public const int CardWidth = 300;
    // Keep retired enum names readable in older layouts.
    public static IEnumerable<WidgetKind> AvailableKinds =>
        Enum.GetValues<WidgetKind>().Where(kind => kind is not (WidgetKind.WorkStatus or WidgetKind.Hydration));
    static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo("zh-CN");
    readonly App app;
    readonly DesktopWidget widget;
    readonly Border surface = new();
    static double ScaleFor(DesktopWidget item) => item.Scale > 0 ? item.Scale : 1;
    public static double WidthFor(DesktopWidget item) => CardWidth * ScaleFor(item);
    public static double HeightFor(DesktopWidget item) => HeightFor(item.Kind) * ScaleFor(item);
    readonly DispatcherTimer timer;
    Palette palette = null!;
    Grid? weatherBody;
    CancellationTokenSource? weatherRequest;
    WeatherReading? reading;
    DateTimeOffset? updated;
    DateTimeOffset nextWeatherRefresh;
    bool weatherUnavailable;
    DateOnly today = DateOnly.FromDateTime(DateTime.Today);
    DateOnly selectedDate;

    public UtilityWindow(App app, DesktopWidget widget)
    {
        this.app = app;
        this.widget = widget;
        selectedDate = today;
        Title = $"DeskNest · {NameFor(widget.Kind)}";
        Width = WidthFor(widget);
        Height = HeightFor(widget);
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        SourceInitialized += (_, _) => app.DesktopLayer.Register(this);
        DpiChanged += app.OnWindowDpiChanged;
        ShowActivated = false;
        FontFamily = (FontFamily)FindResource("InterfaceFont");
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        surface.Margin = new Thickness(3);
        surface.Padding = new Thickness(13, 9, 13, 11);
        surface.CornerRadius = new CornerRadius(14);
        Content = new Viewbox { Stretch = Stretch.Uniform, Child = new Border
        {
            Width = CardWidth, Height = HeightFor(widget.Kind), Child = surface
        } };
        timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = widget.Kind switch
            {
                WidgetKind.Clock or WidgetKind.Focus or WidgetKind.Music => TimeSpan.FromSeconds(1),
                WidgetKind.Photos => TimeSpan.FromSeconds(12),
                WidgetKind.Aquarium => TimeSpan.FromSeconds(10),
                _ => TimeSpan.FromMinutes(1)
            }
        };
        timer.Tick += (_, _) =>
        {
            if (widget.Kind == WidgetKind.Photos) MovePhoto(1);
            else Tick();
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) Tick();
            else
            {
                CancelWeatherRequest();
                CancelTranslation();
                if (widget.Kind == WidgetKind.Notes) FlushNote();
            }
            UpdateTimer();
        };
        Closed += (_, _) =>
        {
            timer.Stop();
            CancelWeatherRequest();
            CancelTranslation();
            quotaRequest?.Cancel();
            mediaClosed = true;
            DetachMediaSession();
            if (widget.Kind == WidgetKind.Notes) FlushNote();
        };
        if (widget.Kind == WidgetKind.Notes)
        {
            noteDraft = widget.Note ?? "";
            noteSaveTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(550) };
            noteSaveTimer.Tick += (_, _) => FlushNote();
        }
        Refresh();
        if (widget.Kind == WidgetKind.Focus)
        {
            UpdateFocus(notify: false);
            UpdateTimer();
        }
    }

    public static (string Name, string Glyph, string Detail, string DarkColor, string LightColor) Describe(WidgetKind kind) => kind switch
    {
        WidgetKind.Clock => ("时钟", "\uE823", "显示本地时间、日期和星期", "#A8CAFF", "#285888"),
        WidgetKind.Weather => ("天气", "\uE753", "查看所选城市的气温和天气", "#9DDCF1", "#1E617B"),
        WidgetKind.Planner => ("计划表", "\uE787", "在月历上查看和安排每日计划", "#ACDEC7", "#25654C"),
        WidgetKind.Notes => ("便签", "\uE70B", "随手记录多行文字，自动保存在本机", "#F8D28D", "#825518"),
        WidgetKind.Focus => ("专注计时", "\uE916", "自定义倒计时，或切换到正向秒表", "#D5BFFF", "#5F4294"),
        WidgetKind.Aquarium => ("桌面鱼缸", "\uE7C3", "看小鱼游动、喂食和成长", "#8DDFEA", "#246878"),
        WidgetKind.Translation => ("随手翻译", "\uE8C1", "翻译短句，支持粘贴和复制结果", "#C7CBFF", "#4652A2"),
        WidgetKind.Photos => ("个性相框", "\uEB9F", "选几张照片，添加文字或自动轮播", "#FFC9AE", "#8A4F3E"),
        WidgetKind.Music => ("正在播放", "\uE8D6", "控制 Windows 当前的媒体播放", "#FFB5CB", "#9B3B60"),
        WidgetKind.GptQuota => ("Codex 额度", "\uE9D2", "查看剩余额度和重置时间", "#A5E6CE", "#256852"),
        WidgetKind.Countdown => ("倒数日", "\uE787", "显示距离自选日期还有多少天", "#EEEEEE", "#454545"),
        WidgetKind.Quote => ("一句话", "\uE70B", "在桌面留一句自己喜欢的话", "#D4EAD5", "#28513E"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    public static string NameFor(WidgetKind kind) => Describe(kind).Name;

    public static FrameworkElement IconFor(WidgetKind kind, Palette colors, double size, Brush accent)
    {
        string? shape = kind switch
        {
            WidgetKind.Aquarium => "M0,2 L5,5 Q10,-1 17,7 Q11,15 5,9 L0,12 Z",
            _ => null
        };
        if (shape is null) return colors.Symbol(Describe(kind).Glyph, size, accent);
        return new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(shape), Fill = accent, Stretch = Stretch.Uniform,
            Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
    }

    public static int HeightFor(WidgetKind kind) => kind switch
    {
        WidgetKind.Clock or WidgetKind.Quote or WidgetKind.Countdown => 148,
        WidgetKind.Weather or WidgetKind.Planner => 180,
        WidgetKind.Photos => 245,
        WidgetKind.Music => 200,
        WidgetKind.GptQuota => 148,
        WidgetKind.Notes => 228,
        WidgetKind.Focus or WidgetKind.Aquarium => 258,
        WidgetKind.Translation => 310,
        _ => 288
    };

    public void Reposition()
    {
        var displays = app.Displays;
        var placement = displays.Find(widget.DisplayPlacements);
        if (placement is { Automatic: false })
        {
            WindowsPlatform.Place(this, displays.Fit(placement, placement.X, placement.Y, placement.Width, placement.Height));
            return;
        }
        var primary = displays.Primary;
        var bounds = app.DefaultWidgetBounds(widget, primary.WorkArea, primary.DpiScale);
        WindowsPlatform.Place(this, (bounds, primary.DpiScale));
    }

    public void Refresh()
    {
        palette = Palette.ForTheme(app.State.Dark);
        Foreground = GlassInk;
        var description = Describe(widget.Kind);
        bool canMove = app.Editing && !widget.Locked;
        surface.Background = Palette.GlassSurface(app.State.Dark);
        surface.BorderBrush = canMove ? palette.Text : Palette.GlassEdge(app.State.Dark);
        surface.BorderThickness = new Thickness(1);
        surface.CornerRadius = new CornerRadius(24);
        surface.Padding = new Thickness(13, 9, 13, 11);
        surface.ContextMenu = BuildMenu();
        if (widget.Kind is WidgetKind.Clock or WidgetKind.Weather or WidgetKind.Planner
            or WidgetKind.Quote or WidgetKind.Countdown or WidgetKind.GptQuota or WidgetKind.Photos or WidgetKind.Music)
        {
            var card = widget.Kind switch
            {
                WidgetKind.Clock => BuildClockFace(),
                WidgetKind.Weather => BuildWeatherCard(),
                WidgetKind.Planner => BuildPlanner(),
                WidgetKind.Quote => BuildQuote(),
                WidgetKind.GptQuota => BuildQuota(),
                WidgetKind.Countdown => BuildCountdown(),
                WidgetKind.Music => BuildMusic(),
                _ => BuildPhotos()
            };
            SetCard(card, canMove);
            return;
        }

        var frame = new DockPanel();
        var title = GlassLabel(description.Name, 13);
        title.FontWeight = FontWeights.SemiBold;
        title.Margin = new Thickness(0, 0, 0, 8);
        DockPanel.SetDock(title, Dock.Top);
        frame.Children.Add(title);
        switch (widget.Kind)
        {
            case WidgetKind.Notes: frame.Children.Add(BuildNotes()); break;
            case WidgetKind.Focus: frame.Children.Add(BuildFocus(GlassInk)); break;
            case WidgetKind.Aquarium: frame.Children.Add(BuildAquarium()); break;
            case WidgetKind.Translation: frame.Children.Add(BuildTranslation()); break;
        }
        var content = new Grid();
        content.Children.Add(frame);
        SetCard(content, canMove);
    }

    FrameworkElement BuildDayPlans()
    {
        var list = new StackPanel();
        var entries = widget.Plans.Select((plan, index) => (plan, index))
            .Where(item => item.plan.Date == selectedDate).ToList();
        if (entries.Count == 0)
        {
            list.Children.Add(GlassLabel(selectedDate == today ? "今天无日程" : "当天无日程", 11, muted: true));
        }
        foreach (var (plan, index) in entries)
        {
            var row = new DockPanel { MinHeight = 22 };
            var check = new CheckBox { IsChecked = plan.Done, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0), ToolTip = "标记完成" };
            var text = GlassLabel(plan.Text, 11);
            text.TextWrapping = TextWrapping.Wrap;
            text.Foreground = plan.Done ? GlassMuted : GlassInk;
            text.TextDecorations = plan.Done ? TextDecorations.Strikethrough : null;
            System.Windows.Automation.AutomationProperties.SetName(check, $"完成：{plan.Text}");
            check.Click += (_, _) =>
            {
                var plans = widget.Plans.ToList();
                plans[index] = plan with { Done = check.IsChecked == true };
                if (!SavePlans(plans)) check.IsChecked = widget.Plans[index].Done;
                text.TextDecorations = check.IsChecked == true ? TextDecorations.Strikethrough : null;
                text.Foreground = check.IsChecked == true ? GlassMuted : GlassInk;
            };
            row.Children.Add(check);
            row.Children.Add(text);
            var actions = new ContextMenu();
            AddMenu(actions, "编辑计划…", () => EditPlan(index));
            AddMenu(actions, "删除计划", () =>
            {
                var plans = widget.Plans.ToList();
                plans.RemoveAt(index);
                if (SavePlans(plans)) Refresh();
            });
            list.Children.Add(new Border
            {
                Background = GlassSheen, CornerRadius = new CornerRadius(6), Padding = new Thickness(4, 2, 4, 2),
                Margin = new Thickness(0, 0, 0, 3), Child = row, ContextMenu = actions
            });
        }
        return new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    void SelectDate(DateOnly date)
    {
        selectedDate = date;
        Refresh();
    }

    void AddPlan()
    {
        var date = selectedDate;
        var text = Dialogs.Text(this, app.State.Dark, "新增计划", date.ToString("yyyy年M月d日", Chinese), "");
        if (text is not null && SavePlans([.. widget.Plans, new PlanEntry(date, text)])) Refresh();
    }

    void EditPlan(int index)
    {
        var plan = widget.Plans[index];
        var text = Dialogs.Text(this, app.State.Dark, "编辑计划", "计划内容", plan.Text);
        if (text is null) return;
        var plans = widget.Plans.ToList();
        plans[index] = plan with { Text = text };
        if (SavePlans(plans)) Refresh();
    }

    bool SavePlans(List<PlanEntry> plans)
    {
        var previous = widget.Plans;
        widget.Plans = plans;
        if (app.Save()) return true;
        widget.Plans = previous;
        return false;
    }

    void ChangeCity()
    {
        var previous = widget.Location;
        var place = Dialogs.ChooseWeatherLocation(this, app.State.Dark, app.Weather, previous);
        if (place is null) return;
        widget.Location = place;
        if (!app.Save()) { widget.Location = previous; return; }
        CancelWeatherRequest();
        reading = null;
        updated = null;
        weatherUnavailable = false;
        nextWeatherRefresh = default;
        Refresh();
        _ = UpdateWeatherAsync();
    }

    async Task UpdateWeatherAsync(bool manual = false)
    {
        if (!IsVisible || widget.Location is not { } location || weatherRequest is not null ||
            (!manual && DateTimeOffset.UtcNow < nextWeatherRefresh)) return;
        using var request = new CancellationTokenSource();
        weatherRequest = request;
        try
        {
            var current = await app.Weather.ReadAsync(location, request.Token);
            if (request.IsCancellationRequested) return;
            reading = current;
            updated = DateTimeOffset.Now;
            weatherUnavailable = false;
            nextWeatherRefresh = DateTimeOffset.UtcNow.AddMinutes(30);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException
            or InvalidDataException or NotSupportedException)
        {
            if (request.IsCancellationRequested) return;
            weatherUnavailable = true;
            nextWeatherRefresh = DateTimeOffset.UtcNow.AddMinutes(5);
        }
        finally
        {
            if (weatherRequest == request)
            {
                weatherRequest = null;
                RenderWeatherCard();
            }
        }
    }

    void CancelWeatherRequest()
    {
        var request = weatherRequest;
        weatherRequest = null;
        request?.Cancel();
    }

    void Tick()
    {
        if (widget.Kind == WidgetKind.Clock) UpdateClock();
        if (widget.Kind == WidgetKind.Weather) _ = UpdateWeatherAsync();
        if (widget.Kind == WidgetKind.Focus) { UpdateFocus(); UpdateTimer(); }
        if (widget.Kind == WidgetKind.Aquarium) RenderAquarium();
        if (widget.Kind == WidgetKind.Music) _ = UpdateMediaAsync();
        if (widget.Kind == WidgetKind.Countdown) UpdateCountdown();
        if (widget.Kind == WidgetKind.GptQuota) _ = RefreshQuotaAsync(live: false);
        if (widget.Kind == WidgetKind.Planner)
        {
            var now = DateOnly.FromDateTime(DateTime.Today);
            if (now == today) return;
            var previous = today;
            today = now;
            if (selectedDate == previous) SelectDate(today);
            else Refresh();
        }
    }

    void UpdateTimer()
    {
        bool needed = widget.Kind switch
        {
            WidgetKind.Notes or WidgetKind.Quote or WidgetKind.Translation => false,
            WidgetKind.Photos => IsVisible && widget.PhotoSlideshow && PhotoPaths.Count > 1,
            WidgetKind.Music => IsVisible,
            WidgetKind.Focus => (widget.Focus?.EndsAt is not null && !focusCompletionAnnounced)
                || (IsVisible && widget.ShowStopwatch && widget.Stopwatch?.StartedAt is not null),
            _ => IsVisible
        };
        if (needed) timer.Start();
        else timer.Stop();
    }

    ContextMenu BuildMenu()
    {
        var menu = new ContextMenu();
        if (widget.Kind == WidgetKind.Weather)
        {
            AddMenu(menu, "选择城市…", ChangeCity);
            if (widget.Location is not null) AddMenu(menu, "刷新天气", () => _ = UpdateWeatherAsync(manual: true));
        }
        if (widget.Kind == WidgetKind.Planner)
        {
            AddMenu(menu, "回到今天", () => SelectDate(DateOnly.FromDateTime(DateTime.Today)));
            AddMenu(menu, "新增计划…", AddPlan);
        }
        if (widget.Kind == WidgetKind.Quote)
        {
            AddMenu(menu, "编辑这句话…", EditQuote);
            if (widget.Note is not null) AddMenu(menu, "清空这句话", () => SaveQuote(null));
        }
        if (widget.Kind == WidgetKind.GptQuota)
        {
            AddMenu(menu, "刷新在线额度", () => _ = RefreshQuotaAsync(live: true));
            AddMenu(menu, "打开官方用量", OpenQuotaUsage);
        }
        if (widget.Kind == WidgetKind.Aquarium) AddAquariumMenu(menu);
        if (widget.Kind == WidgetKind.Countdown) AddMenu(menu, "设置倒数日…", EditCountdown);
        if (widget.Kind == WidgetKind.Photos) AddPhotoMenu(menu);
        var sizes = new MenuItem { Header = "大小" };
        double width = app.Displays.Find(widget.DisplayPlacements)?.Width ?? WidthFor(widget);
        foreach (double scale in new[] { .75, 1, 1.25, 1.5, 1.75 })
        {
            var size = new MenuItem { Header = $"{scale:P0}", IsChecked = Math.Abs(width / CardWidth - scale) < .005 };
            size.Click += (_, _) => CommitScale(scale);
            sizes.Items.Add(size);
        }
        menu.Items.Add(sizes);
        AddMenu(menu, widget.Locked ? "解锁位置" : "锁定位置", () =>
        {
            widget.Locked = !widget.Locked;
            if (!app.Save()) widget.Locked = !widget.Locked;
            Refresh();
        });
        AddMenu(menu, app.Editing ? "退出编辑模式" : "进入编辑模式", app.ToggleEditing);
        AddMenu(menu, "移除小组件…", () => app.RemoveWidget(widget, this));
        return menu;
    }

    static void AddMenu(ItemsControl menu, string label, Action action)
    {
        var item = new MenuItem { Header = label };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }

    TextBlock Label(string text, double size, bool centered = false, bool muted = false) => new()
    {
        Text = text, FontSize = size, Foreground = muted ? palette.Muted : palette.Text,
        VerticalAlignment = VerticalAlignment.Center,
        TextAlignment = centered ? TextAlignment.Center : TextAlignment.Left, TextTrimming = TextTrimming.CharacterEllipsis
    };
}
