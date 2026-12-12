using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace DeskNest;

public partial class App : Application
{
    internal static Uri IconUri => new("pack://application:,,,/Assets/DeskNest.ico");
    static readonly System.Net.Http.HttpClient WeatherHttp = new() { Timeout = TimeSpan.FromSeconds(9) };
    readonly Dictionary<Guid, WidgetWindow> windows = [];
    readonly Dictionary<WidgetKind, UtilityWindow> utilities = [];
    readonly WindowsPlatform platform = new();
    Mutex? instance;
    bool ownsInstance;
    bool smoke;
    string? smokeDirectory;
    Forms.NotifyIcon? tray;
    System.Drawing.Icon? trayIcon;
    Window? settings;
    DispatcherTimer? displayTimer;
    bool displayRefreshRequested;
    internal DisplayLayout Displays { get; private set; } = null!;
    internal DesktopLayer DesktopLayer { get; } = new();
    public DeskState State { get; private set; } = new();
    public bool Editing { get; private set; }
    ConfigStore store = null!;
    public string DataDirectory => store.DirectoryPath;
    public string? RecoveryNotice => store.Notice;
    public DesktopItems Desktop { get; private set; } = null!;
    internal bool IsSmokeTest => smoke;
    internal WeatherService Weather { get; private set; } = new(WeatherHttp);
    internal string CodexHome => smoke ? Path.Combine(DataDirectory, "CodexFixture") : CodexActivity.Home;
    internal TranslationService Translation { get; private set; } = new(new System.Net.Http.HttpClient());

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        smoke = e.Args.Length == 2 && e.Args[0] == "--smoke-test";
        smokeDirectory = smoke ? Path.GetFullPath(e.Args[1]) : null;
        if (smokeDirectory is not null && (Directory.Exists(smokeDirectory) || File.Exists(smokeDirectory)))
        {
            Shutdown(3);
            return;
        }
        string directory = smokeDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskNest");
        store = new ConfigStore(directory);
        DispatcherUnhandledException += HandleUiException;
        try
        {
            instance = new Mutex(false, smoke ? @"Local\DeskNest.Smoke.v1" : @"Local\DeskNest.App.v1");
            try { ownsInstance = instance.WaitOne(0); }
            catch (AbandonedMutexException) { ownsInstance = true; }
            if (!ownsInstance) { Shutdown(2); return; }

            State = store.Load();
            RefreshDisplayLayout();
            Desktop = new DesktopItems(directory, smoke
                ? Path.Combine(directory, "TestDesktop")
                : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            bool first = !File.Exists(store.FilePath) && !File.Exists(store.BackupPath);
            if (first)
            {
                State.Groups.Add(new Group { Name = "我的收纳" });
                store.Save(State);
            }
            if (!smoke) CreateTray();
            foreach (var group in State.Groups) ShowWidget(group);
            foreach (var widget in State.Widgets) OpenWidget(widget);
            SystemEvents.DisplaySettingsChanged += OnDisplayChange;
            SystemEvents.PowerModeChanged += OnPowerChange;
            if (store.Notice is { } notice)
                tray?.ShowBalloonTip(4500, "DeskNest", notice, Forms.ToolTipIcon.Info);
            if (smoke) Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(RunSmoke));
        }
        catch (Exception ex)
        {
            if (!smoke) Report("DeskNest 启动失败", ex);
            else Log(ex);
            Shutdown(1);
        }
    }

    void CreateTray()
    {
        using var iconStream = GetResourceStream(IconUri).Stream;
        trayIcon = new System.Drawing.Icon(iconStream, Forms.SystemInformation.SmallIconSize);
        var menu = new Forms.ContextMenuStrip();
        var visible = new Forms.ToolStripMenuItem();
        var edit = new Forms.ToolStripMenuItem();
        var startup = new Forms.ToolStripMenuItem("开机启动");
        visible.Click += (_, _) => ToggleVisibility();
        edit.Click += (_, _) => ToggleEditing();
        startup.Click += (_, _) => SetStartup();
        menu.Items.Add(visible);
        menu.Items.Add("创建新分组", null, (_, _) => NewGroup());
        var addWidget = new Forms.ToolStripMenuItem("添加小组件");
        foreach (var kind in UtilityWindow.AvailableKinds)
            addWidget.DropDownItems.Add(UtilityWindow.NameFor(kind), null, (_, _) => AddWidget(kind));
        menu.Items.Add(addWidget);
        menu.Items.Add("恢复或迁回桌面项目…", null, (_, _) => ShowStoredItems());
        menu.Items.Add(edit);
        menu.Items.Add("打开设置", null, (_, _) => ShowSettings());
        menu.Items.Add(startup);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("退出 DeskNest", null, (_, _) => Shutdown());
        menu.Opening += (_, _) =>
        {
            visible.Text = State.Hidden ? "显示组件" : "隐藏组件";
            edit.Text = Editing ? "退出编辑模式" : "进入编辑模式";
            try { startup.Checked = WindowsPlatform.StartsWithWindows; }
            catch (Exception ex) { Log(ex); startup.Checked = false; }
        };
        tray = new Forms.NotifyIcon
        {
            Icon = trayIcon, Text = "DeskNest 桌面收纳",
            ContextMenuStrip = menu, Visible = true
        };
        tray.DoubleClick += (_, _) => ShowSettings();
    }

    public void SetStartup()
    {
        try { WindowsPlatform.StartsWithWindows = !WindowsPlatform.StartsWithWindows; }
        catch (Exception ex) { Report("无法更改开机启动", ex); }
    }

    public bool Save(bool reportFailure = true)
    {
        try { store.Save(State); return true; }
        catch (Exception ex)
        {
            if (reportFailure) Report("保存布局失败", ex);
            else Log(ex);
            return false;
        }
    }

    internal void NotifyFocusFinished() =>
        tray?.ShowBalloonTip(4500, "专注计时结束", "本轮专注已完成。", Forms.ToolTipIcon.Info);

    internal void NotifyHydration() =>
        tray?.ShowBalloonTip(4500, "喝水羊驼", "喝口水，回来给羊驼加点水吧。", Forms.ToolTipIcon.Info);

    public void ToggleVisibility()
    {
        State.Hidden = !State.Hidden;
        if (!State.Hidden) RefreshDisplayLayout();
        foreach (var widget in windows.Values)
        {
            if (State.Hidden) widget.HideWidget();
            else widget.ShowWidget();
        }
        foreach (var widget in utilities.Values)
        {
            if (State.Hidden) widget.Hide();
            else { widget.Show(); widget.Reposition(); }
        }
        Save();
    }

    public void ToggleEditing()
    {
        if (State.Hidden) ToggleVisibility();
        Editing = !Editing;
        foreach (var widget in windows.Values) widget.Refresh();
        foreach (var widget in utilities.Values) widget.Refresh();
    }

    public void ToggleTheme()
    {
        State.Dark = !State.Dark;
        foreach (var widget in windows.Values) widget.Refresh();
        foreach (var widget in utilities.Values) widget.Refresh();
        Save();
    }

    internal void AddWidget(WidgetKind kind)
    {
        if (State.Hidden) ToggleVisibility();
        if (!utilities.TryGetValue(kind, out var window))
        {
            var widget = State.Widgets.FirstOrDefault(item => item.Kind == kind);
            if (widget is null)
            {
                widget = new DesktopWidget { Kind = kind };
                State.Widgets.Add(widget);
                if (!Save()) { State.Widgets.Remove(widget); return; }
            }
            window = OpenWidget(widget);
        }
        RepositionUtilities();
        window.Activate();
    }

    UtilityWindow OpenWidget(DesktopWidget widget)
    {
        var window = new UtilityWindow(this, widget);
        utilities.Add(widget.Kind, window);
        window.Closed += (_, _) => utilities.Remove(widget.Kind);
        if (!State.Hidden) { window.Show(); window.Reposition(); }
        return window;
    }

    internal void RepositionUtilities()
    {
        foreach (var window in utilities.Values.Where(window => window.IsVisible)) window.Reposition();
    }

    void RefreshDisplayLayout() => RefreshDisplayLayout(WindowsPlatform.ReadDisplayLayout());

    void RefreshDisplayLayout(DisplayLayout displays)
    {
        Displays = displays;
        // Older layouts only store absolute positions. Capture their reference screen when it is available.
        bool migrated = false;
        foreach (var group in State.Groups)
        {
            if (Displays.Find(group.DisplayPlacements) is null &&
                group.X is int x && group.Y is int y && Displays.Contains(x, y))
            {
                group.DisplayPlacements = Displays.Record(group.DisplayPlacements, x, y, group.Width, group.Height);
                migrated = true;
            }
        }
        foreach (var widget in State.Widgets)
        {
            if (Displays.Find(widget.DisplayPlacements) is null &&
                widget.X is int x && widget.Y is int y && Displays.Contains(x, y))
            {
                widget.DisplayPlacements = Displays.Record(widget.DisplayPlacements, x, y,
                    UtilityWindow.WidthFor(widget), UtilityWindow.HeightFor(widget));
                migrated = true;
            }
        }
        if (migrated) Save(reportFailure: false);
    }

    internal System.Drawing.Rectangle DefaultWidgetBounds(DesktopWidget widget, System.Drawing.Rectangle area, double scale)
    {
        var automatic = State.Widgets.Where(item => item == widget || UsesAutomaticPosition(item)).ToList();
        var sizes = automatic.Select(item =>
        {
            var placement = Displays.Find(item.DisplayPlacements);
            return new System.Drawing.SizeF((float)(placement?.Width ?? UtilityWindow.WidthFor(item)),
                (float)(placement?.Height ?? UtilityWindow.HeightFor(item)));
        }).ToArray();
        return DisplayLayout.ArrangeAutomatic(area, scale, sizes)[automatic.IndexOf(widget)];
    }

    internal bool UsesAutomaticPosition(DesktopWidget item) =>
        Displays.Find(item.DisplayPlacements) is not { Automatic: false };

    internal void RemoveWidget(DesktopWidget widget, Window owner)
    {
        string title = UtilityWindow.NameFor(widget.Kind);
        string message = widget.Kind switch
        {
            WidgetKind.Planner when widget.Plans.Count > 0 => "移除计划表并删除其中的所有计划？",
            WidgetKind.Notes => "移除便签并删除便签内容？",
            WidgetKind.Countdown => "移除倒数日并删除事件？",
            WidgetKind.Aquarium => "移除桌面鱼缸并删除小鱼的成长进度？",
            _ => $"移除「{title}」小组件？"
        };
        if (MessageBox.Show(owner, message, "移除小组件", MessageBoxButton.OKCancel, MessageBoxImage.Question)
            != MessageBoxResult.OK) return;
        int index = State.Widgets.IndexOf(widget);
        State.Widgets.RemoveAt(index);
        if (!Save()) { State.Widgets.Insert(index, widget); return; }
        if (utilities.Remove(widget.Kind, out var window)) window.Close();
        foreach (var remaining in utilities.Values.Where(item => item.IsVisible)) remaining.Reposition();
    }

    void ShowWidget(Group group)
    {
        var widget = new WidgetWindow(this, platform, group, windows.Count);
        windows.Add(group.Id, widget);
        if (!State.Hidden) widget.ShowWidget();
    }

    public void NewGroup(Window? owner = null)
    {
        var name = Dialogs.Text(owner, State.Dark, "新建分组", "分组名称", "新建分组");
        if (name is null) return;
        AddGroup(new Group { Name = name });
    }

    public void AddGroup(Group group)
    {
        State.Groups.Add(group);
        if (State.Hidden) ToggleVisibility();
        ShowWidget(group);
        Save();
    }

    public void RemoveGroup(Group group, Window owner)
    {
        var toRestore = group.Items.Where(item => ShouldRestoreOnRemoval(group, item))
            .Select(item => item.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var message = $"移除分组「{group.Name}」及其收纳记录？";
        if (toRestore.Count > 0) message += $"\n其中 {toRestore.Count} 个没有其他分组引用的项目将恢复桌面显示。";
        if (MessageBox.Show(owner, message,
            "删除分组", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        if (!RestoreDesktopItems(toRestore)) return;
        windows.Remove(group.Id, out var window);
        State.Groups.Remove(group);
        window?.Close();
        Save();
    }

    internal bool ShouldRestoreOnRemoval(Group group, Resource item) => Desktop.IsStowed(item.Path) &&
        !State.Groups.Any(other => other.Items.Any(entry =>
            (other != group || entry != item) &&
            string.Equals(entry.Path, item.Path, StringComparison.OrdinalIgnoreCase)));

    public void RemoveResource(Group group, Resource item)
    {
        if (ShouldRestoreOnRemoval(group, item) && !RestoreDesktopItems([item.Path])) return;
        group.Items.Remove(item);
        Save();
        Refresh(group);
    }

    public void StowDesktopItems(IReadOnlyList<string> paths)
    {
        if (!Save()) return;
        ChangeDesktopItems(paths, Desktop.Stow, "部分桌面项目未能隐藏");
    }

    public bool RestoreDesktopItems(IReadOnlyList<string> paths) =>
        ChangeDesktopItems(paths, Desktop.Restore, "部分桌面项目未能恢复");

    public bool MigrateLegacyShortcuts(IReadOnlyList<string> paths) =>
        ChangeDesktopItems(paths, Desktop.Migrate, "部分旧版快捷方式未能迁回并隐藏");

    bool ChangeDesktopItems(IReadOnlyList<string> paths, Func<string, bool> change, string errorTitle)
    {
        if (paths.Count == 0) return true;
        var affected = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
        var errors = new List<string>();
        foreach (var path in affected)
        {
            try
            {
                if (change(path)) WindowsPlatform.NotifyDesktopItemChanged(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log(ex);
                errors.Add($"{Path.GetFileName(path)} · {ex.Message}");
            }
        }
        foreach (var group in State.Groups.Where(group => group.Items.Any(item => affected.Contains(item.Path))))
            Refresh(group);
        if (errors.Count == 0) return true;
        var details = string.Join("\n", errors.Take(4));
        if (errors.Count > 4) details += $"\n另有 {errors.Count - 4} 项，详情见日志。";
        MessageBox.Show(details, errorTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    public void ShowStoredItems(Window? owner = null) => Dialogs.StoredItems(this, owner);

    public void Refresh(Group group)
    {
        if (windows.TryGetValue(group.Id, out var window)) window.Refresh();
    }

    public void ShowSettings()
    {
        if (settings is not null) { settings.Activate(); return; }
        settings = Dialogs.Settings(this);
        settings.Closed += (_, _) => settings = null;
        settings.Show();
    }

    void OnDisplayChange(object? sender, EventArgs e) => Dispatcher.BeginInvoke(new Action(() => ScheduleReposition(force: true)));
    internal void OnWindowDpiChanged(object sender, DpiChangedEventArgs e) => ScheduleReposition(force: false);
    void OnPowerChange(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) OnDisplayChange(sender, e);
    }

    void ScheduleReposition(bool force)
    {
        displayRefreshRequested |= force;
        displayTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(350), DispatcherPriority.Background,
            (_, _) =>
            {
                displayTimer!.Stop();
                bool forceRefresh = displayRefreshRequested;
                displayRefreshRequested = false;
                var displays = WindowsPlatform.ReadDisplayLayout();
                if (!forceRefresh && displays.Configuration == Displays.Configuration) return;
                RefreshDisplayLayout(displays);
                foreach (var window in windows.Values.Where(window => window.IsVisible)) window.Reposition();
                foreach (var window in utilities.Values.Where(window => window.IsVisible)) window.Reposition();
            }, Dispatcher);
        displayTimer.Stop();
        displayTimer.Start();
    }

    async void RunSmoke()
    {
        try
        {
            var group = State.Groups.Single();
            var window = windows[group.Id];
            if (!window.IsVisible || window.Topmost || !window.AllowsTransparency)
                throw new InvalidOperationException("Unexpected widget window flags.");
            if (new System.Windows.Interop.WindowInteropHelper(window).Handle == 0)
                throw new InvalidOperationException("Widget HWND was not created.");
            var file = Path.Combine(DataDirectory, "测试 ü 空格.txt");
            File.WriteAllText(file, "DeskNest smoke test");
            window.AddPaths([file]);
            window.UpdateLayout();
            var fileName = Path.GetFileName(file);
            var visibleName = FindVisual<TextBlock>(window, text => text.Text == fileName)
                ?? throw new InvalidOperationException("The file name was not rendered.");
            var originalHeight = visibleName.ActualHeight;
            window.ToggleItemNames();
            window.UpdateLayout();
            var hiddenName = FindVisual<TextBlock>(window, text => text.Text == fileName);
            if (group.ShowItemNames || hiddenName?.Visibility != Visibility.Hidden ||
                Math.Abs(hiddenName.ActualHeight - originalHeight) > .1)
                throw new InvalidOperationException("Hiding file names changed the icon row layout.");
            window.ToggleItemNames();
            if (!group.ShowItemNames) throw new InvalidOperationException("File names were not restored.");
            var icon = await platform.ReadIconAsync(file, CancellationToken.None);
            if (icon.Missing || icon.Icon is null) throw new InvalidOperationException("Shell icon was not loaded.");
            var missing = await platform.ReadIconAsync(file + ".missing", CancellationToken.None);
            if (!missing.Missing) throw new InvalidOperationException("Missing resource was not detected.");
            var samples = new[] { "项目资料", "参考文档", "办公模板", "近期归档", "共享文件", "常用工具", "学习资料" }
                .Select(name => Directory.CreateDirectory(Path.Combine(DataDirectory, name)).FullName).ToArray();
            window.AddPaths(samples);
            await window.WhenIconsReady();
            Capture(window, "card");
            if (!HasIcon(window)) throw new InvalidOperationException("The card did not render the Shell icon.");
            window.ToggleItemNames();
            await window.WhenIconsReady();
            Capture(window, "card-icons-only");
            window.ToggleItemNames();
            group.ListView = true;
            window.Refresh();
            await window.WhenIconsReady();
            Capture(window, "card-list");
            if (!HasIcon(window)) throw new InvalidOperationException("The list did not render the Shell icon.");
            group.ListView = false;
            window.ChangeMode(WidgetMode.Mini);
            Capture(window, "mini");
            window.SetExpanded(true);
            await window.WhenIconsReady();
            await Task.Delay(160);
            Capture(window, "panel");
            window.SetExpanded(false);
            ToggleTheme();
            await window.WhenIconsReady();
            await Task.Delay(160);
            Capture(window, "mini-light");
            ToggleTheme();
            group.Items.RemoveAll(item => samples.Contains(item.Path));
            window.ChangeMode(WidgetMode.Panel);
            window.ChangeMode(WidgetMode.Card);
            ToggleEditing();
            ToggleEditing();
            ToggleVisibility();
            if (window.IsVisible) throw new InvalidOperationException("Hide failed.");
            ToggleVisibility();
            if (!window.IsVisible) throw new InvalidOperationException("Show failed.");
            var saved = store.Load().Groups.Single();
            if (saved.Items.Single().Path != file || saved.Mode != WidgetMode.Card || !File.Exists(file))
                throw new InvalidOperationException("Layout round trip failed.");
            await RunShortcutSmoke(group, window);
            RunFolderSmoke(group, window);
            CreateTray();
            if (tray?.Visible != true || tray.Icon is null) throw new InvalidOperationException("Tray initialization failed.");
            ShowSettings();
            if (settings is not { Icon: not null } settingsWindow)
                throw new InvalidOperationException("Settings window icon was not loaded.");
            Capture(settingsWindow, "settings");
            settings?.Close();
            if (settings is not null || !window.IsVisible)
                throw new InvalidOperationException("Closing settings affected the application.");
            await RunUtilitiesSmoke();
            RunDesktopLayerSmoke(window, utilities[WidgetKind.Notes]);
            await RunNewWidgetsSmoke();
            await RunMediaAndCodexSmoke();
            ToggleTheme();
            ShowSettings();
            if (settings is { } lightSettings)
            {
                Capture(lightSettings, "settings-light");
                var picker = Dialogs.WidgetPicker(this, lightSettings);
                picker.Show();
                Capture(picker, "widget-picker");
                picker.Close();
            }
            Capture(utilities[WidgetKind.Notes], "notes-light");
            Capture(utilities[WidgetKind.Focus], "focus-light");
            Capture(utilities[WidgetKind.Aquarium], "aquarium-light");
            Capture(utilities[WidgetKind.Translation], "translation-light");
            settings?.Close();
            File.WriteAllText(Path.Combine(DataDirectory, "smoke-result.txt"), "PASS");
            Shutdown();
        }
        catch (Exception ex) { Log(ex); Shutdown(1); }
    }

    static void RunDesktopLayerSmoke(WidgetWindow group, UtilityWindow utility)
    {
        var application = new Window { Title = "DeskNest window order test", Width = 320, Height = 200 };
        application.Show();
        try
        {
            var applicationHandle = new System.Windows.Interop.WindowInteropHelper(application).Handle;
            foreach (var widget in new Window[] { group, utility })
            {
                widget.Hide();
                widget.Show();
                widget.Activate();

                // An application keeps priority even if a card is shown again or takes focus.
                var widgetHandle = new System.Windows.Interop.WindowInteropHelper(widget).Handle;
                var above = GetWindow(widgetHandle, 3); // GW_HWNDPREV
                while (above != 0 && above != applicationHandle) above = GetWindow(above, 3);
                if (above != applicationHandle)
                    throw new InvalidOperationException($"An application window was covered by {widget.Title}.");
            }
        }
        finally { application.Close(); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern nint GetWindow(nint window, uint relation);

    async Task RunUtilitiesSmoke()
    {
        AddWidget(WidgetKind.Clock);
        AddWidget(WidgetKind.Weather);
        AddWidget(WidgetKind.Planner);
        var addNotes = Dialogs.WidgetPicker(this, utilities[WidgetKind.Planner]);
        addNotes.Show();
        addNotes.UpdateLayout();
        var addButton = FindVisual<Button>(addNotes, item =>
            System.Windows.Automation.AutomationProperties.GetName(item) == "添加便签")
            ?? throw new InvalidOperationException("The widget picker did not offer Notes.");
        addButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        AddWidget(WidgetKind.Focus);
        AddWidget(WidgetKind.Clock);
        if (State.Widgets.Count != 5 || utilities.Values.Any(window => !window.IsVisible))
            throw new InvalidOperationException("Utility widgets were not created and shown exactly once.");

        ToggleEditing();
        if (!Editing || utilities.Values.Any(window => FindVisual<System.Windows.Controls.Primitives.Thumb>(window, _ => true) is null))
            throw new InvalidOperationException("Edit mode did not show widget resize handles.");
        ToggleEditing();

        var area = new System.Drawing.Rectangle(0, 0, 1440, 840);
        var positions = State.Widgets.Select(widget => DefaultWidgetBounds(widget, area, 1)).ToArray();
        for (int i = 0; i < positions.Length; i++)
        {
            if (!area.Contains(positions[i]) || positions.Take(i).Any(other => other.IntersectsWith(positions[i])))
                throw new InvalidOperationException("Default utility positions overlap or extend past the work area.");
        }

        var clock = utilities[WidgetKind.Clock];
        var weather = utilities[WidgetKind.Weather];
        var planner = utilities[WidgetKind.Planner];
        clock.UpdateLayout();
        var time = FindVisual<TextBlock>(clock, text => TimeOnly.TryParseExact(
            System.Windows.Automation.AutomationProperties.GetName(text), "HH:mm:ss", out _))
            ?? throw new InvalidOperationException("Clock time was not rendered.");
        var previousTime = System.Windows.Automation.AutomationProperties.GetName(time);
        for (int attempt = 0; attempt < 8 &&
            System.Windows.Automation.AutomationProperties.GetName(time) == previousTime; attempt++)
            await Task.Delay(500);
        if (System.Windows.Automation.AutomationProperties.GetName(time) == previousTime)
            throw new InvalidOperationException("Clock did not tick.");
        Capture(clock, "clock");
        Capture(weather, "weather-setup");
        if (FindVisual<Button>(weather, button => Equals(button.Content, "选择城市")) is null)
            throw new InvalidOperationException("Weather location setup was not available.");

        var today = DateOnly.FromDateTime(DateTime.Today);
        var data = State.Widgets.Single(widget => widget.Kind == WidgetKind.Planner);
        data.Plans.AddRange([new PlanEntry(today, "整理本周文件"), new PlanEntry(today.AddDays(1), "检查下周计划")]);
        planner.Refresh();
        planner.UpdateLayout();
        var check = FindVisual<CheckBox>(planner, _ => true)
            ?? throw new InvalidOperationException("Today's plan was not rendered.");
        check.IsChecked = true;
        check.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        var plans = store.Load().Widgets.Single(widget => widget.Kind == WidgetKind.Planner).Plans;
        if (!plans.Single(entry => entry.Date == today).Done)
            throw new InvalidOperationException("Plan completion did not persist.");
        Capture(planner, "planner");
        var tomorrow = today.AddDays(1);
        if (tomorrow.Month != today.Month)
        {
            var nextMonth = FindVisual<Button>(planner, button =>
                System.Windows.Automation.AutomationProperties.GetName(button) == "下个月")
                ?? throw new InvalidOperationException("Planner month navigation was not found.");
            nextMonth.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            planner.UpdateLayout();
        }
        var next = FindVisual<Button>(planner, button =>
            System.Windows.Automation.AutomationProperties.GetName(button) ==
            tomorrow.ToString("M月d日", System.Globalization.CultureInfo.GetCultureInfo("zh-CN")))
            ?? throw new InvalidOperationException("Planner date navigation was not found.");
        next.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        planner.UpdateLayout();
        if (FindVisual<TextBlock>(planner, text => text.Text == "检查下周计划") is null)
            throw new InvalidOperationException("Planner date navigation did not show the next day's plan.");

        var notes = utilities[WidgetKind.Notes];
        notes.UpdateLayout();
        var editor = FindVisual<TextBox>(notes, _ => true)
            ?? throw new InvalidOperationException("Note editor was not rendered.");
        const string note = "整理桌面文件\r\n周五前核对本周计划";
        editor.Text = note;
        for (int i = 0; i < 20 && store.Load().Widgets.Single(widget => widget.Kind == WidgetKind.Notes).Note != note; i++)
            await Task.Delay(100);
        if (store.Load().Widgets.Single(widget => widget.Kind == WidgetKind.Notes).Note != note)
            throw new InvalidOperationException("Multiline note did not autosave.");
        notes.Refresh();
        notes.UpdateLayout();
        if (FindVisual<TextBox>(notes, text => text.Text == note) is null)
            throw new InvalidOperationException("Note was lost when refreshing the card.");
        Capture(notes, "notes");

        var focus = utilities[WidgetKind.Focus];
        focus.UpdateLayout();
        ClickFocus("15 分钟");
        ClickFocus("开始");
        await Task.Delay(1250);
        ClickFocus("暂停");
        var focusData = State.Widgets.Single(widget => widget.Kind == WidgetKind.Focus);
        FocusSession? SavedFocus() => store.Load().Widgets.Single(widget => widget.Kind == WidgetKind.Focus).Focus;
        if (SavedFocus() is not { Minutes: 15, Paused: true, EndsAt: null, RemainingSeconds: > 0 and < 900 })
            throw new InvalidOperationException("Focus countdown did not persist when paused.");
        ClickFocus("继续");
        if (SavedFocus()?.EndsAt is not { } deadline || deadline <= DateTimeOffset.UtcNow)
            throw new InvalidOperationException("Focus countdown did not resume.");
        Capture(focus, "focus");
        ClickFocus("重置专注计时");
        if (SavedFocus() != new FocusSession(15, 900))
            throw new InvalidOperationException("Focus countdown did not reset.");
        ClickFocus("25 分钟");
        ClickFocus("开始");
        focusData.Focus = focusData.Focus! with { EndsAt = DateTimeOffset.UtcNow.AddSeconds(1) };

        ToggleVisibility();
        if (utilities.Values.Any(window => window.IsVisible)) throw new InvalidOperationException("Utility hide failed.");
        for (int i = 0; i < 30 && FocusAction() != "再来一轮"; i++) await Task.Delay(100);
        if (FocusAction() != "再来一轮")
            throw new InvalidOperationException("Focus did not complete while widgets were hidden.");
        ToggleVisibility();
        if (utilities.Values.Any(window => !window.IsVisible)) throw new InvalidOperationException("Utility show failed.");
        ClickFocus("重置专注计时");

        string? FocusAction() => FindVisual<Button>(focus, item => item.Content is "再来一轮")?.Content as string;

        void ClickFocus(string name)
        {
            var button = FindVisual<Button>(focus, item => item.IsEnabled &&
                System.Windows.Automation.AutomationProperties.GetName(item) == name)
                ?? throw new InvalidOperationException($"Focus button was not available: {name}");
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        }
    }

    async Task RunNewWidgetsSmoke()
    {
        using var http = new System.Net.Http.HttpClient(new SmokeTranslationHandler());
        Translation = new TranslationService(http);
        var focus = utilities[WidgetKind.Focus];
        Click(focus, "正向秒表");
        Click(focus, "开始");
        await Task.Delay(1250);
        Click(focus, "暂停");
        var focusData = store.Load().Widgets.Single(item => item.Kind == WidgetKind.Focus);
        if (!focusData.ShowStopwatch || focusData.Stopwatch is not { StartedAt: null, ElapsedSeconds: > 0 }
            || focusData.Focus?.Minutes != 25)
            throw new InvalidOperationException("Stopwatch did not persist separately from the countdown.");
        Capture(focus, "stopwatch");
        Click(focus, "专注倒计时");

        AddWidget(WidgetKind.Aquarium);
        var aquarium = utilities[WidgetKind.Aquarium];
        var fishData = State.Widgets.Single(item => item.Kind == WidgetKind.Aquarium);
        fishData.Aquarium = new AquariumState("小泡", 2);
        fishData.AdditionalFish = [new AquariumState("阿蓝", Appearance: "蓝斗鱼")];
        aquarium.Refresh();
        Click(aquarium, "喂食");
        if (store.Load().Widgets.Single(item => item.Kind == WidgetKind.Aquarium).Aquarium is not { Stage: 1, LastFed: not null }
            || store.Load().Widgets.Single(item => item.Kind == WidgetKind.Aquarium).AdditionalFish?.Single() is not { Appearance: "蓝斗鱼", Meals: 0 }
            || FindVisual<Button>(aquarium, item => Equals(item.Content, "已喂食"))?.IsEnabled != false)
            throw new InvalidOperationException("Feeding did not grow the fish or enforce its cooldown.");
        Capture(aquarium, "aquarium");

        AddWidget(WidgetKind.Translation);
        var translation = utilities[WidgetKind.Translation];
        translation.UpdateLayout();
        var input = FindVisual<TextBox>(translation, item => !item.IsReadOnly)
            ?? throw new InvalidOperationException("Translation input is missing.");
        var output = FindVisual<TextBox>(translation, item => item.IsReadOnly)
            ?? throw new InvalidOperationException("Translation output is missing.");
        input.Text = new string('中', 167);
        if (FindVisual<Button>(translation, item => Equals(item.Content, "翻译"))?.IsEnabled != false)
            throw new InvalidOperationException("Translation did not enforce the UTF-8 request limit.");
        input.Text = "Good morning & welcome!";
        Click(translation, "翻译");
        for (int i = 0; i < 20 && output.Text.Length == 0; i++) await Task.Delay(50);
        if (output.Text != "早上好 & 欢迎！")
            throw new InvalidOperationException("Translation did not render the provider result.");
        Capture(translation, "translation");
        Click(translation, "交换原文和译文语言");
        if (input.Text != "早上好 & 欢迎！" || output.Text.Length != 0)
            throw new InvalidOperationException("Swapping translation languages did not carry the text across.");

        static void Click(Window window, string name)
        {
            window.UpdateLayout();
            var button = FindVisual<Button>(window, item => item.IsEnabled &&
                System.Windows.Automation.AutomationProperties.GetName(item) == name)
                ?? throw new InvalidOperationException($"Widget button was not available: {name}");
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        }
    }

    sealed class SmokeTranslationHandler : System.Net.Http.HttpMessageHandler
    {
        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(
            System.Net.Http.HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri?.Host == "translate.googleapis.com")
                return Task.FromResult(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable));
            if (request.RequestUri?.Host != "api.mymemory.translated.net" ||
                !request.RequestUri.Query.Contains("q=Good%20morning%20%26%20welcome%21&langpair=en%7Czh-CN", StringComparison.Ordinal))
                throw new InvalidOperationException("Unexpected translation request.");
            return Task.FromResult(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new System.Net.Http.StringContent(
                    """{"responseStatus":200,"responseData":{"translatedText":"早上好 &amp; 欢迎！"}}""")
            });
        }
    }

    async Task RunMediaAndCodexSmoke()
    {
        var weather = utilities[WidgetKind.Weather];
        using var http = new System.Net.Http.HttpClient(new SmokeWeatherHandler());
        Weather = new WeatherService(http);
        State.Widgets.Single(item => item.Kind == WidgetKind.Weather).Location = new WeatherLocation("香港", 22.3, 114.2);
        ToggleVisibility();
        ToggleVisibility();
        await Until(() => HasText(weather, "27°"));
        if (!HasText(weather, "18时")) throw new InvalidOperationException("Hourly weather did not render.");
        Capture(weather, "weather");

        AddWidget(WidgetKind.Quote);
        var quote = utilities[WidgetKind.Quote];
        const string quoteText = "人生不如意十之八九";
        _ = Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            var editor = Windows.OfType<Window>().Single(window => window.Title == "编辑这句话");
            editor.UpdateLayout();
            var input = FindVisual<TextBox>(editor, _ => true)
                ?? throw new InvalidOperationException("The quote editor did not open.");
            input.Text = quoteText;
            Click(editor, "确定");
        }));
        Click(quote, "编辑这句话");
        if (store.Load().Widgets.Single(item => item.Kind == WidgetKind.Quote).Note != quoteText)
            throw new InvalidOperationException("The desktop quote did not persist.");
        if (!HasText(quote, quoteText)) throw new InvalidOperationException("The desktop quote did not render.");
        Capture(quote, "quote");

        AddWidget(WidgetKind.Countdown);
        var countdown = utilities[WidgetKind.Countdown];
        var countdownData = State.Widgets.Single(item => item.Kind == WidgetKind.Countdown);
        countdownData.Countdown = new CountdownItem("旅行", DateOnly.FromDateTime(DateTime.Today).AddDays(12));
        var cardMenu = FindVisual<Border>(countdown, item => item.ContextMenu?.Items.OfType<MenuItem>()
            .Any(entry => Equals(entry.Header, "大小")) == true)?.ContextMenu
            ?? throw new InvalidOperationException("Widget size menu is missing.");
        var sizes = cardMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "大小"));
        sizes.Items.OfType<MenuItem>().ElementAt(2).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        countdown.UpdateLayout();
        var savedCountdown = store.Load().Widgets.Single(item => item.Kind == WidgetKind.Countdown);
        var savedSize = Displays.Find(savedCountdown.DisplayPlacements);
        var primary = Displays.Primary;
        double expectedWidth = DefaultWidgetBounds(countdownData, primary.WorkArea, primary.DpiScale).Width / primary.DpiScale;
        if (savedSize is not { Width: 375, Automatic: true } || savedCountdown.Countdown != countdownData.Countdown ||
            Math.Abs(countdown.ActualWidth - expectedWidth) > 1 || !HasText(countdown, "12 天"))
            throw new InvalidOperationException($"Countdown or scale check failed (width {countdown.ActualWidth}, saved width {savedSize?.Width}, label visible {HasText(countdown, "12 天")}).");
        Capture(countdown, "countdown");

        AddWidget(WidgetKind.Photos);
        var photos = utilities[WidgetKind.Photos];
        var first = Path.Combine(DataDirectory, "weather.png");
        var second = Path.Combine(DataDirectory, "clock.png");
        photos.SetPhotoPaths([first, second]);
        var initial = FindVisual<Image>(photos, _ => true)?.Source;
        Click(photos, "下一张照片");
        if (initial is null || FindVisual<Image>(photos, _ => true)?.Source is not { } next || ReferenceEquals(initial, next) ||
            store.Load().Widgets.Single(item => item.Kind == WidgetKind.Photos).PhotoPaths?.Count != 2)
            throw new InvalidOperationException("Photo selection or navigation failed.");
        Capture(photos, "photo-frame");

        AddWidget(WidgetKind.Music);
        var music = utilities[WidgetKind.Music];
        music.UpdateLayout();
        if (FindVisual<Slider>(music, _ => true) is null || !HasText(music, "暂无播放"))
            throw new InvalidOperationException("The system media card did not render its idle state.");
        Capture(music, "music");

        var now = DateTimeOffset.Now;
        var folder = Path.Combine(CodexHome, "sessions", now.ToString("yyyy/MM/dd", System.Globalization.CultureInfo.InvariantCulture));
        Directory.CreateDirectory(folder);
        File.WriteAllLines(Path.Combine(folder, "rollout-fixture.jsonl"),
        [
            """{"type":"session_meta","payload":{"id":"fixture","cwd":"C:\\桌面管理器"}}""",
            "{\"type\":\"response_item\",\"payload\":\"" + new string('x', 800 * 1024) + "\"}",
            System.Text.Json.JsonSerializer.Serialize(new
            {
                timestamp = now, type = "event_msg", payload = new
                {
                    type = "token_count", rate_limits = new
                    {
                        limit_id = "codex",
                        primary = new { used_percent = 28, window_minutes = 300, resets_at = now.AddHours(4).ToUnixTimeSeconds() },
                        secondary = new { used_percent = 99, window_minutes = 10080, resets_at = now.AddDays(3).ToUnixTimeSeconds() }
                    }
                }
            })
        ]);
        AddWidget(WidgetKind.GptQuota);
        var quota = utilities[WidgetKind.GptQuota];
        await Until(() => HasText(quota, "72%") && HasText(quota, "1%"));
        quota.UpdateLayout();
        if (FindVisual<Button>(quota, _ => true) is not null)
            throw new InvalidOperationException("The quota card unexpectedly has a clickable overlay.");
        Capture(quota, "codex-quota");
        static bool HasText(Window window, string text) => FindVisual<TextBlock>(window, item => item.Text == text) is not null;
        static async Task Until(Func<bool> check, int attempts = 30)
        {
            for (int i = 0; i < attempts; i++)
            {
                if (check()) return;
                await Task.Delay(100);
            }
            throw new InvalidOperationException("Expected widget state did not render.");
        }
        static void Click(Window window, string name)
        {
            window.UpdateLayout();
            var button = FindVisual<Button>(window, item => item.IsEnabled &&
                System.Windows.Automation.AutomationProperties.GetName(item) == name)
                ?? throw new InvalidOperationException($"Widget button was not available: {name}");
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            window.UpdateLayout();
        }
    }

    sealed class SmokeWeatherHandler : System.Net.Http.HttpMessageHandler
    {
        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(
            System.Net.Http.HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new System.Net.Http.StringContent(
                    """{"current":{"time":"2026-11-13T17:45","temperature_2m":27,"apparent_temperature":29,"weather_code":1},"daily":{"temperature_2m_min":[22],"temperature_2m_max":[30]},"hourly":{"time":["2026-11-13T17:00","2026-11-13T18:00","2026-11-13T19:00","2026-11-13T20:00","2026-11-13T21:00","2026-11-13T22:00","2026-11-13T23:00"],"temperature_2m":[27,26,25,24,24,23,23],"weather_code":[1,2,3,61,80,2,0]}}""",
                    System.Text.Encoding.UTF8, "application/json")
            });
    }

    static T? FindVisual<T>(DependencyObject element, Func<T, bool> match) where T : DependencyObject
    {
        if (element is T item && match(item)) return item;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            if (FindVisual(VisualTreeHelper.GetChild(element, i), match) is { } result) return result;
        return null;
    }

    async Task RunShortcutSmoke(Group group, WidgetWindow window)
    {
        Directory.CreateDirectory(Desktop.DesktopDirectory);
        var path = Path.Combine(Desktop.DesktopDirectory, "桌面 ü 快捷方式.lnk");
        var workDirectory = Directory.CreateDirectory(Path.Combine(DataDirectory, "工作目录")).FullName;
        var target = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        var shellType = Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!;
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic link = shell.CreateShortcut(path);
            try
            {
                link.TargetPath = target;
                link.Arguments = "/d /q /c echo desk-shortcut>launch.txt";
                link.WorkingDirectory = workDirectory;
                link.WindowStyle = 7;
                link.Save();
            }
            finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(link); }
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }

        var originalBytes = File.ReadAllBytes(path);
        window.AddPaths([path]);
        StowDesktopItems([path]);
        if (!File.Exists(path) || !Desktop.IsStowed(path) || Desktop.Resolve(path) != path ||
            !File.GetAttributes(path).HasFlag(FileAttributes.Hidden))
            throw new InvalidOperationException("Shortcut was not hidden at the original path.");
        await WindowsPlatform.OpenAsync(Desktop.Resolve(path), false);
        var marker = Path.Combine(workDirectory, "launch.txt");
        for (int retry = 0; retry < 50 && !File.Exists(marker); retry++) await Task.Delay(100);
        if (!File.Exists(marker) || File.ReadAllText(marker).Trim() != "desk-shortcut")
            throw new InvalidOperationException("Stowed shortcut did not preserve its arguments or working directory.");

        var copy = GroupOperations.Copy(group);
        AddGroup(copy);
        RemoveResource(group, group.Items.Single(item => item.Path == path));
        if (!Desktop.IsStowed(path)) throw new InvalidOperationException("Shared shortcut was restored too early.");
        RemoveResource(copy, copy.Items.Single(item => item.Path == path));
        if (Desktop.IsStowed(path) || File.GetAttributes(path).HasFlag(FileAttributes.Hidden) ||
            !File.ReadAllBytes(path).SequenceEqual(originalBytes))
            throw new InvalidOperationException("The final removal did not restore the shortcut intact.");
    }

    void RunFolderSmoke(Group group, WidgetWindow window)
    {
        var path = Directory.CreateDirectory(Path.Combine(Desktop.DesktopDirectory, "工作资料 ü")).FullName;
        var child = Path.Combine(path, "保留.txt");
        File.WriteAllText(child, "original");
        window.AddPaths([path]);
        StowDesktopItems([path]);
        if (!File.GetAttributes(path).HasFlag(FileAttributes.Hidden) || Desktop.Resolve(path) != path ||
            !File.Exists(child) || File.GetAttributes(child).HasFlag(FileAttributes.Hidden))
            throw new InvalidOperationException("Folder hiding changed its path or child attributes.");
        RemoveResource(group, group.Items.Single(item => item.Path == path));
        if (File.GetAttributes(path).HasFlag(FileAttributes.Hidden) || File.ReadAllText(child) != "original")
            throw new InvalidOperationException("Folder visibility was not restored.");
    }

    static bool HasIcon(DependencyObject element)
    {
        if (element is Image { Source: not null }) return true;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            if (HasIcon(VisualTreeHelper.GetChild(element, i))) return true;
        return false;
    }

    void Capture(FrameworkElement view, string name)
    {
        view.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(view);
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
            (int)Math.Ceiling(view.ActualWidth * dpi.DpiScaleX),
            (int)Math.Ceiling(view.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(view);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var output = File.Create(Path.Combine(DataDirectory, name + ".png"));
        encoder.Save(output);
    }

    void HandleUiException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        if (smoke) { Log(e.Exception); Shutdown(1); }
        else Report("操作未完成", e.Exception);
        e.Handled = true;
    }

    public void Report(string message, Exception error)
    {
        Log(error);
        MessageBox.Show(error.Message, message, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    void Log(Exception error)
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            var path = Path.Combine(DataDirectory, "DeskNest.log");
            if (File.Exists(path) && new FileInfo(path).Length > 1024 * 1024)
                File.Move(path, path + ".old", overwrite: true);
            File.AppendAllText(path, $"{DateTimeOffset.Now:O} {error}\n");
        }
        catch (Exception) { System.Diagnostics.Trace.WriteLine(error); }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplayChange;
        SystemEvents.PowerModeChanged -= OnPowerChange;
        displayTimer?.Stop();
        var menu = tray?.ContextMenuStrip;
        tray?.Dispose();
        trayIcon?.Dispose();
        menu?.Dispose();
        if (ownsInstance) instance?.ReleaseMutex();
        instance?.Dispose();
        base.OnExit(e);
    }
}

