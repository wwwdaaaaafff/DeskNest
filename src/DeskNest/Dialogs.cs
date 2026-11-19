using System.Globalization;

namespace DeskNest;

internal static class Dialogs
{
    public static bool? ChooseImport(Window owner, bool dark, int count, bool allowReference = true)
    {
        var palette = Palette.ForTheme(dark);
        var window = Create(owner, "收纳桌面项目", 460, palette);
        var body = Body(window);
        body.Children.Add(new TextBlock
        {
            Text = $"原地隐藏 {count} 个桌面项目？",
            FontSize = 17, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap
        });
        body.Children.Add(new TextBlock
        {
            Text = "文件、文件夹和快捷方式留在原路径，但隐藏后可能无法在普通上传窗口中看到。可随时恢复桌面显示。",
            Foreground = palette.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0)
        });
        if (WindowsPlatform.ShowsHiddenItems)
            body.Children.Add(new TextBlock
            {
                Text = "Windows 当前开启了「显示隐藏的项目」，隐藏后桌面仍可能显示淡色图标。",
                Foreground = palette.Accent, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0)
            });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 15, 0, 0) };
        bool? choice = null;
        AddAction("取消", () => window.Close()).IsCancel = true;
        if (allowReference) AddAction("保留在桌面", () => { choice = false; window.DialogResult = true; });
        var confirm = AddAction("隐藏并收纳", () => { choice = true; window.DialogResult = true; }, emphasized: true);
        confirm.IsDefault = true;
        body.Children.Add(actions);
        window.ShowDialog();
        return choice;

        Button AddAction(string label, Action action, bool emphasized = false)
        {
            var button = palette.Button(label, label, emphasized);
            button.Margin = new Thickness(6, 0, 0, 0);
            button.Click += (_, _) => action();
            actions.Children.Add(button);
            return button;
        }
    }

    public static void StoredItems(App app, Window? owner)
    {
        var palette = Palette.ForTheme(app.State.Dark);
        var window = Create(owner, "恢复或迁回桌面项目", 550, palette);
        var body = Body(window);
        var note = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = palette.Muted };
        body.Children.Add(note);
        var list = new ListBox
        {
            SelectionMode = SelectionMode.Extended, DisplayMemberPath = nameof(StoredEntry.Name), MinHeight = 88,
            MaxHeight = 270, Margin = new Thickness(0, 8, 0, 10), Background = palette.Surface,
            Foreground = palette.Text, BorderBrush = palette.Outline
        };
        body.Children.Add(list);
        var actions = new WrapPanel();
        body.Children.Add(actions);
        var selected = AddAction("恢复所选");
        var all = AddAction("全部恢复");
        var migrate = AddAction("迁回旧版快捷方式并隐藏");
        var open = AddAction("打开旧版收纳目录");
        var close = AddAction("关闭");
        selected.Click += (_, _) =>
        {
            app.RestoreDesktopItems(list.SelectedItems.OfType<StoredEntry>().Select(item => item.Path).ToList());
            Reload();
        };
        all.Click += (_, _) =>
        {
            if (MessageBox.Show(window, "恢复所有收纳项目的桌面显示？旧版移动的快捷方式也会回到原路径。", "全部恢复",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            app.RestoreDesktopItems(app.Desktop.ListStowed());
            Reload();
        };
        migrate.Click += (_, _) =>
        {
            var legacy = app.Desktop.ListLegacy();
            if (MessageBox.Show(window, $"将 {legacy.Count} 个旧版快捷方式迁回原路径并原地隐藏？同名项目会保留。",
                "迁回旧版快捷方式", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            app.MigrateLegacyShortcuts(legacy);
            Reload();
        };
        open.Click += async (_, _) =>
        {
            try { await WindowsPlatform.OpenAsync(app.Desktop.VaultDirectory, false); }
            catch (Exception ex) { app.Report("无法打开收纳目录", ex); }
        };
        close.IsCancel = true;
        list.SelectionChanged += (_, _) => selected.IsEnabled = list.SelectedItems.Count > 0;
        Reload();
        window.ShowDialog();

        void Reload()
        {
            var entries = app.Desktop.ListStowed();
            note.Text = entries.Count == 0 ? "暂无已收纳的桌面项目。" :
                $"已收纳 {entries.Count} 个项目。恢复桌面显示后，分组入口仍可使用。";
            list.ItemsSource = entries.Select(path => new StoredEntry(
                app.Desktop.IsLegacy(path) ? $"{Path.GetFileName(path)}（旧版移出）" : Path.GetFileName(path), path)).ToList();
            all.IsEnabled = entries.Count > 0;
            migrate.Visibility = app.Desktop.ListLegacy().Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            open.Visibility = Directory.Exists(app.Desktop.VaultDirectory) ? Visibility.Visible : Visibility.Collapsed;
            selected.IsEnabled = false;
        }

        Button AddAction(string label)
        {
            var button = palette.Button(label, label, emphasized: true);
            button.Margin = new Thickness(0, 0, 6, 3);
            actions.Children.Add(button);
            return button;
        }
    }

    sealed record StoredEntry(string Name, string Path);

    public static string? Text(Window? owner, bool dark, string title, string label, string value, int maxLength = 1024)
    {
        var palette = Palette.ForTheme(dark);
        var window = Create(owner, title, 425, palette);
        var body = Body(window);
        var input = palette.TextBox(value);
        input.MaxLength = maxLength;
        Field(body, palette, label, input);
        window.Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
        string? result = null;
        Footer(window, body, palette, () =>
        {
            result = input.Text.Trim();
            if (result.Length == 0) { input.Focus(); return; }
            window.DialogResult = true;
        });
        return window.ShowDialog() == true ? result : null;
    }

    public static bool Appearance(Window owner, bool dark, Group group)
    {
        var palette = Palette.ForTheme(dark);
        var window = Create(owner, "分组外观", 464, palette);
        var body = Body(window);
        body.Children.Add(new TextBlock
        {
            Text = group.Name, FontSize = 20, FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 8)
        });
        var icon = Field(body, palette, "分组图标（文字或 Emoji）", palette.TextBox(group.Icon));
        icon.MaxLength = 12;
        var color = Field(body, palette, "背景色（例如 #263547，留空使用主题）", palette.TextBox(group.Color ?? ""));
        var layout = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
        body.Children.Add(layout);
        var columns = NumberField("每行图标（2–12）", group.Columns, true);
        var size = NumberField("图标尺寸（16–64）", group.IconSize, false);
        var spacing = NumberField("图标间距（0–16）", group.Spacing, true);
        var radius = NumberField("圆角（0–36）", group.Radius, false);
        var opacity = new Slider
        {
            Minimum = Group.MinOpacity, Maximum = Group.MaxOpacity, Value = group.Opacity,
            IsSnapToTickEnabled = true, TickFrequency = 1, SmallChange = 1, LargeChange = 10
        };
        var opacityLabel = new TextBlock
        {
            Text = $"背景不透明度  {group.Opacity}%", Foreground = palette.Text, Margin = new Thickness(0, 14, 0, 5)
        };
        opacity.ValueChanged += (_, _) => opacityLabel.Text = $"背景不透明度  {opacity.Value:0}%";
        System.Windows.Automation.AutomationProperties.SetName(opacity, "背景不透明度（50–100%）");
        body.Children.Add(opacityLabel);
        body.Children.Add(opacity);
        var title = new CheckBox { Content = "显示卡片和面板标题", IsChecked = group.ShowTitle,
            Foreground = palette.Text, Margin = new Thickness(0, 12, 0, 0) };
        body.Children.Add(title);
        Footer(window, body, palette, () =>
        {
            string background = color.Text.Trim();
            bool validColor = background.Length == 0 ||
                (background.Length == 7 && background[0] == '#' && background.Skip(1).All(Uri.IsHexDigit));
            if (!validColor || !Read(columns, 2, 12, out int c) || !Read(size, 16, 64, out int s) ||
                !Read(spacing, 0, 16, out int g) || !Read(radius, 0, 36, out int r))
            {
                MessageBox.Show(window, "请检查颜色格式和各项允许范围。", "检查外观设置");
                return;
            }
            group.Icon = string.IsNullOrWhiteSpace(icon.Text) ? "📁" : icon.Text.Trim();
            group.Color = background.Length > 0 ? background : null;
            group.Columns = c;
            group.IconSize = s;
            group.Spacing = g;
            group.Radius = r;
            group.Opacity = (int)opacity.Value;
            group.ShowTitle = title.IsChecked == true;
            window.DialogResult = true;
        });
        return window.ShowDialog() == true;

        TextBox NumberField(string label, int value, bool left)
        {
            var cell = new StackPanel { Margin = left ? new Thickness(0, 0, 6, 0) : new Thickness(6, 0, 0, 0) };
            layout.Children.Add(cell);
            return Field(cell, palette, label, palette.TextBox(value.ToString(CultureInfo.InvariantCulture)));
        }
    }

    public static Window Settings(App app)
    {
        var window = Create(null, "DeskNest 设置", 556, Palette.ForTheme(app.State.Dark));
        window.ShowInTaskbar = true;
        void Render()
        {
            var palette = Palette.ForTheme(app.State.Dark);
            window.Background = palette.Background;
            window.Foreground = palette.Text;
            WindowsPlatform.SetCaptionColors(window, palette.Background.Color, palette.Text.Color);
            var body = Body(window);
            body.Margin = new Thickness(27, 23, 27, 21);
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 22) };
            var create = palette.Button("新建分组", "新建分组", emphasized: true);
            create.VerticalAlignment = VerticalAlignment.Center;
            create.Padding = new Thickness(12, 7, 12, 7);
            create.Click += (_, _) => app.NewGroup(window);
            DockPanel.SetDock(create, Dock.Right);
            header.Children.Add(create);
            header.Children.Add(new TextBlock
            {
                Text = "桌面收纳设置", FontSize = 25, FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });
            body.Children.Add(header);
            var desktop = SettingsSection(body, palette, "桌面组件");
            Setting(desktop, palette, "\uE710", "添加小组件", "倒数日、正在播放、Codex 额度等",
                "选择组件", () => ChooseWidget(app, window));
            Setting(desktop, palette, "\uE790", "外观", app.State.Dark ? "深色主题" : "浅色主题",
                app.State.Dark ? "切换到浅色" : "切换到深色", () => { app.ToggleTheme(); Render(); });
            Setting(desktop, palette, "\uE70F", "布局编辑", app.Editing ? "编辑模式" : "日常模式",
                app.Editing ? "退出编辑模式" : "进入编辑模式", () => { app.ToggleEditing(); Render(); });
            Setting(desktop, palette, "\uE7F4", "桌面显示", app.State.Hidden ? "组件已隐藏" : "组件已显示",
                app.State.Hidden ? "显示组件" : "隐藏组件", () => { app.ToggleVisibility(); Render(); });
            var system = SettingsSection(body, palette, "系统与数据");
            string startup;
            try { startup = WindowsPlatform.StartsWithWindows ? "已启用" : "已关闭"; }
            catch (Exception) { startup = "状态不可用"; }
            Setting(system, palette, "\uE7E8", "开机启动", startup, startup == "已启用" ? "关闭启动" : "启用启动",
                () => { app.SetStartup(); Render(); });
            Setting(system, palette, "\uE8B7", "布局和备份", app.RecoveryNotice ?? "布局保存在当前 Windows 用户目录。",
                "打开数据目录", async () =>
                {
                    try
                    {
                        Directory.CreateDirectory(app.DataDirectory);
                        await WindowsPlatform.OpenAsync(app.DataDirectory, false);
                    }
                    catch (Exception ex) { app.Report("无法打开数据目录", ex); }
                });
            Setting(system, palette, "\uE777", "桌面收纳", "恢复桌面显示，或迁回旧版移出的快捷方式。",
                "恢复或迁回", () => app.ShowStoredItems(window));
            body.Children.Add(new TextBlock { Text = "DeskNest 1.2.0  ·  桌面兼容模式", Foreground = palette.Muted,
                FontSize = 11, Margin = new Thickness(0, 13, 0, 0) });
        }
        Render();
        return window;
    }

    static void ChooseWidget(App app, Window owner) => WidgetPicker(app, owner).ShowDialog();

    internal static Window WidgetPicker(App app, Window owner)
    {
        var palette = Palette.ForTheme(app.State.Dark);
        var window = Create(owner, "添加小组件", 444, palette);
        var body = Body(window);
        foreach (var kind in UtilityWindow.AvailableKinds)
        {
            var (name, _, detail, darkColor, lightColor) = UtilityWindow.Describe(kind);
            bool added = app.State.Widgets.Any(widget => widget.Kind == kind);
            var accent = Palette.Brush(app.State.Dark ? darkColor : lightColor);
            var row = new DockPanel { MinHeight = 44 };
            var icon = new Border
            {
                Width = 36, Height = 36, CornerRadius = new CornerRadius(9),
                Background = Palette.Brush(Color.FromArgb(33, accent.Color.R, accent.Color.G, accent.Color.B)),
                Margin = new Thickness(0, 0, 11, 0), Child = UtilityWindow.IconFor(kind, palette, 18, accent)
            };
            row.Children.Add(icon);
            var action = new TextBlock
            {
                Text = added ? "打开" : "添加", Foreground = palette.Accent,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0)
            };
            DockPanel.SetDock(action, Dock.Right);
            row.Children.Add(action);
            var copy = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            copy.Children.Add(new TextBlock { Text = name, FontSize = 14, FontWeight = FontWeights.SemiBold });
            copy.Children.Add(new TextBlock { Text = detail, Foreground = palette.Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap });
            row.Children.Add(copy);
            var button = palette.Button(row, $"{action.Text}{name}");
            button.Background = palette.Surface;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Padding = new Thickness(11, 7, 11, 7);
            button.Margin = new Thickness(0, 0, 0, 7);
            button.Click += (_, _) => { window.Close(); app.AddWidget(kind); };
            body.Children.Add(button);
        }
        return window;
    }

    public static WeatherLocation? ChooseWeatherLocation(Window owner, bool dark, WeatherService weather, WeatherLocation? current)
    {
        var palette = Palette.ForTheme(dark);
        var window = Create(owner, "选择天气城市", 410, palette);
        var body = Body(window);
        using var lifetime = new CancellationTokenSource();
        window.Closed += (_, _) => lifetime.Cancel();
        var searchRow = new DockPanel();
        var search = palette.Button("搜索", "搜索城市", emphasized: true);
        search.Margin = new Thickness(7, 0, 0, 0);
        DockPanel.SetDock(search, Dock.Right);
        searchRow.Children.Add(search);
        var input = palette.TextBox(current?.Name ?? "");
        input.MaxLength = 80;
        System.Windows.Automation.AutomationProperties.SetName(input, "城市名称");
        searchRow.Children.Add(input);
        Field(body, palette, "输入城市名称", searchRow);
        var status = new TextBlock
        {
            Text = "城市搜索和天气由 Open-Meteo 提供。", Foreground = palette.Muted,
            Margin = new Thickness(0, 9, 0, 7), TextWrapping = TextWrapping.Wrap
        };
        body.Children.Add(status);
        var results = new ListBox
        {
            DisplayMemberPath = nameof(WeatherLocation.Label), Background = palette.Surface,
            Foreground = palette.Text, BorderBrush = palette.Outline, MinHeight = 80, MaxHeight = 200
        };
        body.Children.Add(results);
        WeatherLocation? location = null;
        void Accept()
        {
            if (results.SelectedItem is WeatherLocation selected)
            {
                location = selected;
                window.DialogResult = true;
            }
        }
        Footer(window, body, palette, Accept);
        results.MouseDoubleClick += (_, _) => Accept();
        window.Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
        input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (search.IsEnabled) search.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        search.Click += async (_, _) =>
        {
            var query = input.Text.Trim();
            if (query.Length < 2) { status.Text = "请输入至少两个字符。"; return; }
            search.IsEnabled = false;
            results.ItemsSource = null;
            status.Text = "正在搜索…";
            try
            {
                var places = await weather.SearchAsync(query, lifetime.Token);
                if (lifetime.IsCancellationRequested) return;
                results.ItemsSource = places;
                status.Text = places.Count == 0 ? "未找到城市。可以尝试拼音或英文名。" : "请选择一个搜索结果。";
                if (places.Count > 0) results.SelectedIndex = 0;
            }
            catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or OperationCanceledException
                or System.Text.Json.JsonException or NotSupportedException)
            {
                if (!lifetime.IsCancellationRequested) status.Text = "搜索暂不可用，请检查网络后重试。";
            }
            finally { if (!lifetime.IsCancellationRequested) search.IsEnabled = true; }
        };
        return window.ShowDialog() == true ? location : null;
    }

    public static DateOnly? ChoosePlanDate(Window owner, bool dark, DateOnly current)
    {
        var palette = Palette.ForTheme(dark);
        var window = Create(owner, "选择计划日期", 290, palette);
        var body = Body(window);
        var date = current.ToDateTime(TimeOnly.MinValue);
        var calendar = new System.Windows.Controls.Calendar
        {
            DisplayDate = date, SelectedDate = date, HorizontalAlignment = HorizontalAlignment.Center,
            Language = System.Windows.Markup.XmlLanguage.GetLanguage("zh-CN")
        };
        body.Children.Add(calendar);
        Footer(window, body, palette, () =>
        {
            if (calendar.SelectedDate.HasValue) window.DialogResult = true;
        });
        return window.ShowDialog() == true ? DateOnly.FromDateTime(calendar.SelectedDate!.Value) : null;
    }

    static Window Create(Window? owner, string title, int width, Palette palette)
    {
        var window = new Window
        {
            Title = title, Width = width, MaxHeight = SystemParameters.WorkArea.Height,
            Icon = System.Windows.Media.Imaging.BitmapFrame.Create(App.IconUri),
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Owner = owner, ResizeMode = ResizeMode.NoResize, Background = palette.Background, Foreground = palette.Text,
            ShowInTaskbar = owner is null, FontFamily = (FontFamily)Application.Current.FindResource("InterfaceFont"),
            FontSize = 13, UseLayoutRounding = true, SnapsToDevicePixels = true
        };
        window.SourceInitialized += (_, _) => WindowsPlatform.SetCaptionColors(window, palette.Background.Color, palette.Text.Color);
        return window;
    }

    static StackPanel Body(Window window)
    {
        var stack = new StackPanel { Margin = new Thickness(23, 20, 23, 20) };
        window.Content = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        return stack;
    }

    static T Field<T>(StackPanel body, Palette palette, string text, T field) where T : FrameworkElement
    {
        body.Children.Add(new TextBlock { Text = text, Foreground = palette.Muted, Margin = new Thickness(0, 7, 0, 3) });
        System.Windows.Automation.AutomationProperties.SetName(field, text);
        body.Children.Add(field);
        return field;
    }

    static bool Read(TextBox box, int min, int max, out int value) =>
        int.TryParse(box.Text, CultureInfo.InvariantCulture, out value) && value >= min && value <= max;

    static void Footer(Window window, StackPanel body, Palette palette, Action accept)
    {
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0) };
        var cancel = palette.Button("取消", "取消");
        cancel.IsCancel = true;
        footer.Children.Add(cancel);
        var confirm = palette.Button("确定", "确定", emphasized: true);
        confirm.IsDefault = true;
        confirm.Margin = new Thickness(8, 0, 0, 0);
        confirm.Click += (_, _) => accept();
        footer.Children.Add(confirm);
        body.Children.Add(footer);
    }

    static StackPanel SettingsSection(StackPanel body, Palette palette, string title)
    {
        body.Children.Add(new TextBlock
        {
            Text = title, Foreground = palette.Muted, FontSize = 12, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(2, 0, 0, 7)
        });
        var rows = new StackPanel();
        body.Children.Add(new Border
        {
            Child = rows, Background = palette.Surface, BorderBrush = palette.Outline, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(11), Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 0, 15)
        });
        return rows;
    }

    static void Setting(StackPanel body, Palette palette, string glyph, string title, string detail, string action, Action run)
    {
        if (body.Children.Count > 0)
            body.Children.Add(new Border { Height = 1, Background = palette.Outline, Margin = new Thickness(43, 0, 0, 0) });
        var row = new DockPanel { Margin = new Thickness(2, 7, 0, 7), MinHeight = 39 };
        var icon = new Border
        {
            Width = 31, Height = 31, CornerRadius = new CornerRadius(7), Background = palette.AccentFill,
            Margin = new Thickness(0, 0, 10, 0), Child = palette.Symbol(glyph, 15, palette.Accent)
        };
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        var button = palette.Button(action, action, emphasized: true);
        button.VerticalAlignment = VerticalAlignment.Center;
        button.Margin = new Thickness(12, 0, 0, 0);
        button.Padding = new Thickness(10, 5, 10, 5);
        button.Click += (_, _) => run();
        DockPanel.SetDock(button, Dock.Right);
        row.Children.Add(button);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold });
        text.Children.Add(new TextBlock { Text = detail, Foreground = palette.Muted, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0) });
        row.Children.Add(text);
        body.Children.Add(row);
    }
}

