using System.Windows.Controls.Primitives;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using Microsoft.Win32;

namespace DeskNest;

internal sealed class WidgetWindow : Window
{
    readonly App app;
    readonly WindowsPlatform platform;
    readonly WidgetViewModel viewModel;
    readonly int index;
    readonly Border surface = new();
    readonly DockPanel layout = new();
    readonly Grid frame = new();
    readonly Dictionary<string, (ImageSource? Icon, bool Missing)> iconCache = new(StringComparer.OrdinalIgnoreCase);
    CancellationTokenSource? iconLoad;
    Task iconRendering = Task.CompletedTask;
    StackPanel? resourceHost;
    TextBlock? pageLabel;
    StackPanel? pageNavigation;
    Palette palette = null!;
    int modalDepth;
    ContextMenu? openMenu;
    Group Group => viewModel.Group;
    bool CanMove => app.Editing && !Group.Locked;
    public WidgetWindow(App app, WindowsPlatform platform, Group group, int index)
    {
        this.app = app;
        this.platform = platform;
        this.index = index;
        viewModel = new WidgetViewModel(group);
        DataContext = viewModel;
        viewModel.PageChanged += RenderResources;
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
        AllowDrop = true;
        DragOver += OnDragOver;
        Drop += OnDrop;
        Deactivated += (_, _) => MaybeCollapse();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && viewModel.Expanded) { e.Handled = true; SetExpanded(false); }
        };
        Closed += (_, _) => CancelIconLoad();
        surface.Margin = new Thickness(3);
        frame.Children.Add(surface);
        Content = new Viewbox { Stretch = Stretch.Uniform, Child = frame };
        surface.Child = layout;
        Refresh();
    }

    public void ShowWidget()
    {
        iconCache.Clear();
        Refresh();
        WindowState = WindowState.Normal;
        Show();
        Reposition();
    }

    public void HideWidget()
    {
        Hide();
        CancelIconLoad();
        if (viewModel.Expanded) SetExpanded(false);
    }

    public void Reposition()
    {
        var displays = app.Displays;
        var placement = displays.Find(Group.DisplayPlacements);
        SetFrameSize(placement?.Width ?? Group.Width, placement?.Height ?? Group.Height);
        var origin = displays.Primary.WorkArea.Location;
        int offset = 44 + (index % 8) * 29;
        int x = placement?.X ?? Group.X ?? origin.X + offset;
        int y = placement?.Y ?? Group.Y ?? origin.Y + offset;
        if (!displays.Contains(x, y))
            (x, y) = (origin.X + offset, origin.Y + offset);
        WindowsPlatform.Place(this, displays.Fit(placement, x, y, frame.Width, frame.Height));
    }

    void SetFrameSize(double width, double height)
    {
        frame.Width = viewModel.IsMini ? 144 : viewModel.Expanded ? Math.Max(410, width) : width;
        frame.Height = viewModel.IsMini ? 95 : viewModel.IsCollapsed ? 46 :
            viewModel.Expanded ? Math.Max(390, height) : height;
    }

    void SavePlacement(double width, double height)
    {
        var previous = Group.DisplayPlacements;
        var (x, y) = WindowsPlatform.Position(this);
        Group.DisplayPlacements = app.Displays.Record(previous, x, y, width, height);
        if (!app.Save()) Group.DisplayPlacements = previous;
        Reposition();
    }

    public void Refresh()
    {
        palette = Palette.ForTheme(app.State.Dark);
        Foreground = palette.Text;
        Color? tint = null;
        if (Group.Color is { } value)
        {
            try { tint = (Color)ColorConverter.ConvertFromString(value); }
            catch (FormatException) { }
        }
        double opacity = Group.Opacity / 100d;
        surface.Background = Palette.GlassSurface(app.State.Dark, opacity, tint);
        surface.BorderBrush = CanMove ? palette.Text : Palette.GlassEdge(app.State.Dark);
        surface.BorderThickness = new Thickness(1);
        surface.CornerRadius = new CornerRadius(Group.Radius);
        surface.Padding = new Thickness(viewModel.IsMini ? 5 : 7);
        Title = $"DeskNest · {Group.Name}";
        if (!IsVisible)
        {
            var placement = app.Displays.Find(Group.DisplayPlacements);
            SetFrameSize(placement?.Width ?? Group.Width, placement?.Height ?? Group.Height);
            Width = frame.Width;
            Height = frame.Height;
        }
        layout.Children.Clear();
        layout.LastChildFill = true;
        resourceHost = null;
        pageLabel = null;
        pageNavigation = null;
        surface.ContextMenu = BuildGroupMenu();

        if (viewModel.IsMini) BuildMini();
        else BuildGroup();
        if (IsVisible) Reposition();
    }

    void BuildMini()
    {
        var content = new Grid();
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(GroupIcon(27));
        var name = ReadableLabel(Group.Name, 12, centered: true);
        name.Margin = new Thickness(0, 3, 0, 0);
        text.Children.Add(name);
        var button = palette.Button(text, $"展开 {Group.Name}");
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Padding = new Thickness(6, 0, 6, 0);
        button.Click += (_, _) => SetExpanded(true);
        content.Children.Add(button);
        if (CanMove)
        {
            var drag = DragHandle("⠿", "拖动分组");
            drag.HorizontalAlignment = HorizontalAlignment.Right;
            drag.VerticalAlignment = VerticalAlignment.Bottom;
            content.Children.Add(drag);
        }
        layout.Children.Add(content);
    }

    void BuildGroup()
    {
        var header = new Grid { MinHeight = 24, Margin = new Thickness(0, 0, 0, viewModel.IsCollapsed ? 0 : 4) };
        var title = Group.ShowTitle ? Group.Name : CanMove ? "拖动分组" : "";
        if (title.Length > 0)
            header.Children.Add(DragHandle(title, CanMove ? "拖动分组" : Group.Name, centered: !viewModel.IsPanel));
        else header.Visibility = Visibility.Collapsed;
        AddDock(header, Dock.Top);
        if (viewModel.IsCollapsed) return;

        if (viewModel.IsPanel)
        {
            var controls = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var search = palette.TextBox(viewModel.Query);
            search.Padding = new Thickness(30, 4, 8, 4);
            search.ToolTip = "按名称或路径搜索";
            System.Windows.Automation.AutomationProperties.SetName(search, "搜索分组内资源");
            var hint = Label("搜索名称或路径", 12, muted: true);
            hint.IsHitTestVisible = false;
            hint.Margin = new Thickness(30, 0, 0, 0);
            hint.VerticalAlignment = VerticalAlignment.Center;
            hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            var searchField = new Grid();
            searchField.Children.Add(search);
            var searchIcon = palette.Symbol("\uE721", 13, palette.Muted);
            searchIcon.HorizontalAlignment = HorizontalAlignment.Left;
            searchIcon.Margin = new Thickness(10, 0, 0, 0);
            searchIcon.IsHitTestVisible = false;
            searchField.Children.Add(searchIcon);
            searchField.Children.Add(hint);
            search.TextChanged += (_, _) =>
            {
                hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                viewModel.SetQuery(search.Text);
                RenderResources();
            };
            controls.Children.Add(searchField);
            AddDock(controls, Dock.Top);
        }

        var footer = new DockPanel();
        if (CanMove && !viewModel.Expanded)
        {
            var thumb = new Thumb { Width = 22, Height = 22, Cursor = Cursors.SizeNWSE,
                ToolTip = "拖动调整组件大小", Background = palette.Hover };
            var thumbTemplate = new ControlTemplate(typeof(Thumb));
            var marker = new FrameworkElementFactory(typeof(TextBlock));
            marker.SetValue(TextBlock.TextProperty, "◢");
            marker.SetValue(TextBlock.ForegroundProperty, palette.Muted);
            marker.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Center);
            thumbTemplate.VisualTree = marker;
            thumb.Template = thumbTemplate;
            Point start = default;
            double startWidth = 0, startHeight = 0;
            thumb.DragStarted += (_, _) =>
            {
                start = PointToScreen(Mouse.GetPosition(this));
                (startWidth, startHeight) = (Width, Height);
            };
            thumb.DragDelta += (_, _) =>
            {
                var delta = PointToScreen(Mouse.GetPosition(this)) - start;
                var dpi = VisualTreeHelper.GetDpi(this);
                Width = Math.Clamp(startWidth + delta.X / dpi.DpiScaleX, Math.Min(245, startWidth), 1600);
                Height = Math.Clamp(startHeight + delta.Y / dpi.DpiScaleY, Math.Min(150, startHeight), 1100);
                SetFrameSize(Width, Height);
            };
            thumb.DragCompleted += (_, e) =>
            {
                if (e.Canceled) Reposition();
                else SavePlacement(Width, Height);
            };
            DockPanel.SetDock(thumb, Dock.Right);
            footer.Children.Add(thumb);
        }
        var navigation = pageNavigation = new StackPanel { Orientation = Orientation.Horizontal };
        var previous = palette.IconButton("\uE76B", "上一页");
        previous.Command = viewModel.Previous;
        var next = palette.IconButton("\uE76C", "下一页");
        next.Margin = new Thickness(4, 0, 0, 0);
        next.Command = viewModel.Next;
        navigation.Children.Add(previous);
        navigation.Children.Add(next);
        DockPanel.SetDock(navigation, Dock.Right);
        footer.Children.Add(navigation);
        pageLabel = ReadableLabel("", 11, muted: true);
        pageLabel.VerticalAlignment = VerticalAlignment.Center;
        footer.Children.Add(pageLabel);
        AddDock(footer, Dock.Bottom);

        resourceHost = new StackPanel();
        var scroll = new ScrollViewer { Content = resourceHost, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        layout.Children.Add(scroll);
        RenderResources();
    }



    FrameworkElement DragHandle(string text, string tip, bool centered = false)
    {
        var label = ReadableLabel(text, 12, centered: centered);
        label.VerticalAlignment = VerticalAlignment.Center;
        var handle = new Border { Child = label, Background = Brushes.Transparent, MinHeight = 24,
            Padding = new Thickness(3, 0, 2, 0), ToolTip = tip, Cursor = CanMove ? Cursors.SizeAll : Cursors.Arrow };
        handle.MouseLeftButtonDown += (_, e) =>
        {
            if (!CanMove || e.ButtonState != MouseButtonState.Pressed) return;
            var before = WindowsPlatform.Position(this);
            DragMove();
            if (WindowsPlatform.Position(this) == before) return;
            var placement = app.Displays.Find(Group.DisplayPlacements);
            var width = viewModel.IsMini || viewModel.Expanded ? placement?.Width ?? Group.Width : Width;
            var height = viewModel.IsMini || viewModel.Expanded || viewModel.IsCollapsed
                ? placement?.Height ?? Group.Height : Height;
            SavePlacement(width, height);
        };
        return handle;
    }

    TextBlock GroupIcon(double size) => Group.Icon == "📁"
        ? palette.Symbol("\uE8B7", size)
        : ReadableLabel(Group.Icon, size, centered: true);

    void RenderResources()
    {
        if (resourceHost is null) return;
        CancelIconLoad();
        var load = iconLoad = new CancellationTokenSource();
        resourceHost.Children.Clear();
        bool list = Group.ListView;
        int columns = list ? 1 : Group.Columns;
        var resources = viewModel.ReadPage(list ? 32 : columns * (viewModel.IsPanel ? 8 : 4));
        pageLabel!.Text = viewModel.PageLabel;
        pageLabel.Visibility = viewModel.PageCount > 1 ? Visibility.Visible : Visibility.Collapsed;
        pageNavigation!.Visibility = viewModel.PageCount > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (resources.Count == 0)
        {
            if (viewModel.Query.Length > 0)
            {
                var noMatches = ReadableLabel("没有匹配的资源", 12);
                noMatches.TextAlignment = TextAlignment.Center;
                noMatches.Margin = new Thickness(0, 9, 0, 0);
                resourceHost.Children.Add(noMatches);
                return;
            }
            return;
        }
        var grid = new UniformGrid { Columns = columns };
        var pending = new List<Task>(resources.Count);
        resourceHost.Children.Add(grid);
        foreach (var item in resources)
        {
            double size = list ? Math.Max(12, Group.IconSize / 2d) : Group.IconSize;
            var icon = new Image { Width = size, Height = size, Stretch = Stretch.Uniform };
            var placeholder = Label("▧", Math.Max(10, size * .6), muted: true, centered: true);
            var iconBox = new Grid { Width = size, Height = size };
            placeholder.VerticalAlignment = VerticalAlignment.Center;
            iconBox.Children.Add(placeholder);
            iconBox.Children.Add(icon);
            var text = ReadableLabel(item.Name, 11, centered: !list);
            text.VerticalAlignment = VerticalAlignment.Center;
            text.Visibility = Group.ShowItemNames ? Visibility.Visible : Visibility.Hidden;
            if (!list)
            {
                text.TextWrapping = TextWrapping.Wrap;
                text.LineHeight = 14;
                text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
                text.Height = 28;
                text.VerticalAlignment = VerticalAlignment.Top;
            }
            var cell = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(iconBox, list ? Dock.Left : Dock.Top);
            iconBox.Margin = list ? new Thickness(0, 0, 6, 0) : new Thickness(0, 0, 0, 2);
            if (!list) iconBox.HorizontalAlignment = HorizontalAlignment.Center;
            cell.Children.Add(iconBox);
            cell.Children.Add(text);
            var stowed = app.Desktop.IsStowed(item.Path);
            var button = palette.Button(cell, stowed ? $"已收纳 · {item.Name}" : item.Path);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Margin = list ? new Thickness(0, Group.Spacing / 4d, 0, Group.Spacing / 4d) : new Thickness(Group.Spacing / 2d);
            button.MinHeight = list ? 20 : 25;
            button.Padding = list ? new Thickness(4, 0, 4, 0) : new Thickness(2, 2, 2, 2);
            var menu = Menu();
            menu.Opened += (_, _) => PopulateResourceMenu(menu, item);
            button.ContextMenu = menu;
            button.Click += async (_, _) => await Open(item, false);
            grid.Children.Add(button);
            pending.Add(LoadIcon(item, icon, placeholder, button, load.Token));
        }
        iconRendering = Task.WhenAll(pending);
    }

    internal Task WhenIconsReady() => iconRendering;

    async Task LoadIcon(Resource item, Image image, TextBlock placeholder, Button button, CancellationToken cancellation)
    {
        try
        {
            var path = app.Desktop.Resolve(item.Path);
            if (!iconCache.TryGetValue(path, out var result))
            {
                result = await platform.ReadIconAsync(path, cancellation);
                if (cancellation.IsCancellationRequested) return;
                if (iconCache.Count >= 512) iconCache.Clear();
                if (!result.Missing) iconCache[path] = result;
            }
            image.Source = result.Icon;
            if (result.Missing)
            {
                placeholder.Text = "!";
                placeholder.Foreground = palette.Accent;
                button.ToolTip = $"资源暂不可用：{item.Path}";
            }
            else if (result.Icon is not null) placeholder.Visibility = Visibility.Collapsed;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine(ex);
            if (!cancellation.IsCancellationRequested) button.ToolTip = $"无法读取图标：{item.Path}";
        }
    }

    void CancelIconLoad()
    {
        iconLoad?.Cancel();
        iconLoad?.Dispose();
        iconLoad = null;
        iconRendering = Task.CompletedTask;
    }

    public void AddPaths(IEnumerable<string> paths)
    {
        if (GroupOperations.Add(Group, paths) > 0) SaveAndRefresh();
    }

    void ImportPaths(string[] paths)
    {
        AddPaths(paths);
    }

    void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) ImportPaths(paths);
        e.Handled = true;
    }

    void PickFiles()
    {
        WithModal(() =>
        {
            var picker = new OpenFileDialog { Title = "添加资源", Multiselect = true, DereferenceLinks = false };
            if (picker.ShowDialog(this) == true) ImportPaths(picker.FileNames);
        });
    }

    void PickDesktopFiles()
    {
        WithModal(() =>
        {
            var picker = new OpenFileDialog
            {
                Title = "选择要添加的文件或快捷方式", InitialDirectory = app.Desktop.DesktopDirectory,
                Multiselect = true, DereferenceLinks = false
            };
            if (picker.ShowDialog(this) == true) ImportPaths(picker.FileNames);
        });
    }

    void StowExisting(IEnumerable<Resource> items)
    {
        var paths = items.Select(item => item.Path).Where(app.Desktop.CanStow).ToArray();
        if (paths.Length == 0)
        {
            MessageBox.Show(this, "此分组里没有可原地隐藏的个人桌面项目。", "收纳桌面项目");
            return;
        }
        WithModal(() =>
        {
            if (Dialogs.ChooseImport(this, app.State.Dark, paths.Length, allowReference: false) == true)
                app.StowDesktopItems(paths);
        });
    }

    void PickFolder()
    {
        WithModal(() =>
        {
            var picker = new OpenFolderDialog
            {
                Title = "添加文件夹", Multiselect = true, InitialDirectory = app.Desktop.DesktopDirectory
            };
            if (picker.ShowDialog(this) == true) ImportPaths(picker.FolderNames);
        });
    }

    public void ChangeMode(WidgetMode mode)
    {
        viewModel.SetExpanded(false);
        Group.Mode = mode;
        SaveAndRefresh();
    }

    public void SetExpanded(bool expanded)
    {
        viewModel.SetExpanded(expanded);
        Refresh();
        if (expanded) Activate();
        surface.BeginAnimation(OpacityProperty, new DoubleAnimation(.66, 1,
            TimeSpan.FromMilliseconds(145)) { FillBehavior = FillBehavior.Stop });
    }

    void MaybeCollapse()
    {
        if (!viewModel.Expanded) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (viewModel.Expanded && !IsActive && modalDepth == 0 && openMenu?.IsOpen != true)
                SetExpanded(false);
        }));
    }

    async Task Open(Resource item, bool reveal)
    {
        try
        {
            var actualPath = app.Desktop.Resolve(item.Path);
            await WindowsPlatform.OpenAsync(actualPath, reveal, actualPath != item.Path ? Path.GetDirectoryName(item.Path) : null);
        }
        catch (FileNotFoundException)
        {
            WithModal(() =>
            {
                if (MessageBox.Show(this, "资源暂不可用。是否重新定位？", "资源失效",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                    Relocate(item);
            });
        }
        catch (Exception ex) { app.Report("无法打开资源", ex); }
    }

    void Relocate(Resource item)
    {
        WithModal(() =>
        {
            var path = Dialogs.Text(this, app.State.Dark, "重新定位", "输入新的文件或文件夹完整路径", item.Path);
            if (path is null || !Path.IsPathFullyQualified(path)) return;
            path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            if (!File.Exists(path) && !Directory.Exists(path))
            {
                MessageBox.Show(this, "找不到该文件或文件夹。", "重新定位");
                return;
            }
            if (Group.Items.Any(other => other != item && string.Equals(other.Path, path, StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show(this, "此分组已包含该资源。", "重新定位");
                return;
            }
            iconCache.Remove(item.Path);
            iconCache.Remove(path);
            item.Path = path;
            SaveAndRefresh();
        });
    }

    ContextMenu BuildGroupMenu()
    {
        var menu = Menu();
        AddMenu(menu, "从桌面添加文件（保留原位置）…", PickDesktopFiles);
        AddMenu(menu, "原地隐藏本组的桌面项目…", () => StowExisting(Group.Items));
        AddMenu(menu, "添加文件…", PickFiles);
        AddMenu(menu, "添加文件夹…", PickFolder);
        if (Group.Mode == WidgetMode.Card)
            AddMenu(menu, Group.Collapsed ? "展开卡片" : "折叠卡片", () =>
            {
                Group.Collapsed = !Group.Collapsed;
                SaveAndRefresh();
            });
        if (viewModel.Expanded) AddMenu(menu, "关闭展开面板", () => SetExpanded(false));
        var modes = new MenuItem { Header = "显示形态" };
        foreach (var mode in new[] { ("迷你文件夹", WidgetMode.Mini), ("桌面卡片", WidgetMode.Card), ("展开面板", WidgetMode.Panel) })
            AddMenu(modes, mode.Item1, () => ChangeMode(mode.Item2), selected: Group.Mode == mode.Item2);
        menu.Items.Add(modes);
        var views = new MenuItem { Header = "文件排列" };
        AddMenu(views, "图标网格", () => ChangeResourceView(false), selected: !Group.ListView);
        AddMenu(views, "紧凑列表", () => ChangeResourceView(true), selected: Group.ListView);
        menu.Items.Add(views);
        AddMenu(menu, Group.ShowItemNames ? "隐藏文件名称（只显示图标）" : "显示文件名称", ToggleItemNames);
        var sort = new MenuItem { Header = "资源排序" };
        foreach (var (label, order) in new[] { ("手动顺序", ResourceSort.Manual), ("按名称", ResourceSort.Name), ("按类型", ResourceSort.Type) })
            AddMenu(sort, label, () => { Group.Sort = order; SaveAndRefresh(); }, selected: Group.Sort == order);
        menu.Items.Add(sort);
        AddMenu(menu, "重命名…", () => WithModal(() =>
        {
            var name = Dialogs.Text(this, app.State.Dark, "重命名分组", "分组名称", Group.Name);
            if (name is not null) { Group.Name = name; SaveAndRefresh(); }
        }));
        AddMenu(menu, "外观…", () => WithModal(() =>
        {
            if (Dialogs.Appearance(this, app.State.Dark, Group)) SaveAndRefresh();
        }));
        AddMenu(menu, Group.Locked ? "解锁位置" : "锁定位置", () => { Group.Locked = !Group.Locked; SaveAndRefresh(); });
        AddMenu(menu, app.Editing ? "退出编辑模式" : "进入编辑模式", app.ToggleEditing);
        menu.Items.Add(new Separator());
        AddMenu(menu, "复制分组", () => app.AddGroup(GroupOperations.Copy(Group)));
        AddMenu(menu, "删除分组…", () => WithModal(() => app.RemoveGroup(Group, this)));
        AddMenu(menu, "设置", app.ShowSettings);
        return menu;
    }

    void PopulateResourceMenu(ContextMenu menu, Resource item)
    {
        menu.Items.Clear();
        AddMenu(menu, "打开", async () => await Open(item, false));
        AddMenu(menu, "打开所在位置", async () => await Open(item, true));
        AddMenu(menu, "复制原路径", () => Clipboard.SetText(item.Path));
        bool stowed = app.Desktop.IsStowed(item.Path);
        if (stowed)
            AddMenu(menu, "恢复桌面显示", () => app.RestoreDesktopItems([item.Path]));
        else if (app.Desktop.CanStow(item.Path))
            AddMenu(menu, "原地隐藏此桌面项目…", () => StowExisting([item]));
        AddMenu(menu, "更改显示名称…", () => WithModal(() =>
        {
            var name = Dialogs.Text(this, app.State.Dark, "更改显示名称", "显示名称", item.Name);
            if (name is not null) { item.Alias = name; SaveAndRefresh(); }
        }));
        if (!stowed) AddMenu(menu, "重新定位…", () => Relocate(item));
        if (Group.Sort == ResourceSort.Manual)
        {
            int position = Group.Items.IndexOf(item);
            if (position > 0) AddMenu(menu, "向前移一位", () => Reorder(item, -1));
            if (position + 1 < Group.Items.Count) AddMenu(menu, "向后移一位", () => Reorder(item, 1));
        }
        var move = new MenuItem { Header = "移至分组" };
        foreach (var group in app.State.Groups.Where(group => group != Group && !group.Items.Any(other =>
            string.Equals(other.Path, item.Path, StringComparison.OrdinalIgnoreCase))))
            AddMenu(move, group.Name, () =>
            {
                if (!GroupOperations.Move(Group, group, item)) return;
                app.Refresh(group);
                SaveAndRefresh();
            });
        if (move.Items.Count > 0) menu.Items.Add(move);
        menu.Items.Add(new Separator());
        AddMenu(menu, app.ShouldRestoreOnRemoval(Group, item) ? "从分组移除并恢复到桌面" : "从分组移除",
            () => app.RemoveResource(Group, item));
    }

    void Reorder(Resource item, int offset)
    {
        if (GroupOperations.Reorder(Group, item, offset)) SaveAndRefresh();
    }

    void SaveAndRefresh() { app.Save(); Refresh(); }

    void ChangeResourceView(bool list)
    {
        Group.ListView = list;
        SaveAndRefresh();
    }

    internal void ToggleItemNames()
    {
        Group.ShowItemNames = !Group.ShowItemNames;
        SaveAndRefresh();
    }

    void WithModal(Action action)
    {
        modalDepth++;
        try { action(); }
        finally { modalDepth--; MaybeCollapse(); }
    }

    ContextMenu Menu()
    {
        var menu = new ContextMenu { FontFamily = FontFamily };
        menu.Opened += (_, _) => openMenu = menu;
        menu.Closed += (_, _) => { if (openMenu == menu) openMenu = null; MaybeCollapse(); };
        return menu;
    }

    static void AddMenu(ItemsControl menu, string title, Action action, bool selected = false)
    {
        var item = new MenuItem { Header = title, IsCheckable = selected, IsChecked = selected };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }

    Button ActionButton(string label, string tip, Action action)
    {
        var button = palette.Button(label, tip);
        button.Click += (_, _) => action();
        return button;
    }

    Button IconAction(string glyph, string tip, Action action)
    {
        var button = palette.IconButton(glyph, tip);
        button.Click += (_, _) => action();
        return button;
    }



    TextBlock Label(string text, double size, bool muted = false, bool centered = false) => new()
    {
        Text = text, FontSize = size, Foreground = muted ? palette.Muted : palette.Text,
        TextTrimming = TextTrimming.CharacterEllipsis,
        TextAlignment = centered ? TextAlignment.Center : TextAlignment.Left
    };

    TextBlock ReadableLabel(string text, double size, bool muted = false, bool centered = false)
    {
        var label = Label(text, size, muted, centered);
        label.Effect = new DropShadowEffect
        {
            Color = app.State.Dark ? Colors.Black : Colors.White, ShadowDepth = 1, BlurRadius = 3, Opacity = .9
        };
        return label;
    }

    void AddDock(UIElement element, Dock dock)
    {
        DockPanel.SetDock(element, dock);
        layout.Children.Add(element);
    }
}

