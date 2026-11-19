namespace DeskNest;

internal sealed partial class UtilityWindow
{
    TextBlock focusTime = null!;
    TextBlock focusStatus = null!;
    ProgressBar focusProgress = null!;
    Button focusToggle = null!;
    Button focusReset = null!;
    Button customFocus = null!;
    FrameworkElement focusDurationRow = null!;
    readonly List<(int Minutes, Button Button)> focusPresets = [];
    bool focusCompletionAnnounced;
    FocusSession CurrentFocus => widget.Focus ?? new FocusSession(25, 25 * 60);
    StopwatchSession CurrentStopwatch => widget.Stopwatch ?? new StopwatchSession();

    FrameworkElement BuildFocus(Brush accent)
    {
        var body = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var modes = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 5) };
        foreach (bool stopwatch in new[] { false, true })
        {
            string name = stopwatch ? "正向秒表" : "专注倒计时";
            var mode = palette.Button(name, name, emphasized: widget.ShowStopwatch == stopwatch);
            mode.Click += (_, _) =>
            {
                if (widget.ShowStopwatch == stopwatch) return;
                widget.ShowStopwatch = stopwatch;
                if (!app.Save()) { widget.ShowStopwatch = !stopwatch; return; }
                Refresh();
                UpdateTimer();
            };
            modes.Children.Add(mode);
        }
        body.Children.Add(modes);
        var presets = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 3) };
        focusDurationRow = presets;
        focusPresets.Clear();
        foreach (int minutes in new[] { 15, 25, 45 })
        {
            var preset = palette.Button($"{minutes} 分", $"{minutes} 分钟");
            preset.Margin = new Thickness(2, 0, 2, 0);
            preset.Click += (_, _) =>
            {
                if (CurrentFocus.Minutes != minutes) SaveFocus(new FocusSession(minutes, minutes * 60));
            };
            presets.Children.Add(preset);
            focusPresets.Add((minutes, preset));
        }
        customFocus = palette.Button("自定", "自定义倒计时");
        customFocus.Click += (_, _) =>
        {
            string? value = Dialogs.Text(this, app.State.Dark, "倒计时时长", "输入 1 到 120 分钟", CurrentFocus.Minutes.ToString());
            if (value is null) return;
            if (int.TryParse(value, out int minutes) && minutes is >= 1 and <= 120)
                SaveFocus(new FocusSession(minutes, minutes * 60));
            else MessageBox.Show(this, "请输入 1 到 120 之间的整数。", "倒计时时长");
        };
        presets.Children.Add(customFocus);
        body.Children.Add(presets);

        focusTime = Label("", 40, centered: true);
        focusTime.Foreground = accent;
        focusTime.FontWeight = FontWeights.Light;
        body.Children.Add(focusTime);
        focusProgress = new ProgressBar
        {
            Height = 4, Minimum = 0, Maximum = 1, Foreground = accent, Background = palette.Outline,
            BorderThickness = new Thickness(0), Margin = new Thickness(2, 1, 2, 5)
        };
        System.Windows.Automation.AutomationProperties.SetName(focusProgress, "专注进度");
        body.Children.Add(focusProgress);
        focusStatus = Label("", 11, centered: true, muted: true);
        body.Children.Add(focusStatus);

        var actions = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(0, 6, 0, 0) };
        focusToggle = palette.Button("开始", "开始", emphasized: true);
        focusToggle.Margin = new Thickness(2, 0, 2, 0);
        focusToggle.Click += (_, _) => ToggleFocus();
        focusReset = palette.Button("重置", "重置专注计时");
        focusReset.Margin = new Thickness(2, 0, 2, 0);
        focusReset.Click += (_, _) =>
        {
            if (widget.ShowStopwatch) SaveStopwatch(new StopwatchSession());
            else SaveFocus(new FocusSession(CurrentFocus.Minutes, CurrentFocus.Minutes * 60));
        };
        actions.Children.Add(focusToggle);
        actions.Children.Add(focusReset);
        body.Children.Add(actions);
        RenderFocus(CurrentFocus, CurrentFocus.SecondsAt(DateTimeOffset.UtcNow));
        return body;
    }

    void ToggleFocus()
    {
        if (widget.ShowStopwatch)
        {
            var watch = CurrentStopwatch;
            var instant = DateTimeOffset.UtcNow;
            SaveStopwatch(watch.StartedAt is null ? watch with { StartedAt = instant } : new StopwatchSession(watch.SecondsAt(instant)));
            return;
        }
        var session = CurrentFocus;
        var now = DateTimeOffset.UtcNow;
        int seconds = session.SecondsAt(now);
        if (session.EndsAt is not null && seconds > 0)
        {
            SaveFocus(session with { RemainingSeconds = seconds, EndsAt = null, Paused = true });
            return;
        }
        if (seconds == 0) seconds = session.Minutes * 60;
        SaveFocus(session with { RemainingSeconds = seconds, EndsAt = now.AddSeconds(seconds), Paused = false });
    }

    void SaveStopwatch(StopwatchSession session)
    {
        var previous = widget.Stopwatch;
        widget.Stopwatch = session;
        if (!app.Save()) widget.Stopwatch = previous;
        UpdateFocus();
        UpdateTimer();
    }

    void SaveFocus(FocusSession session)
    {
        var previous = widget.Focus;
        widget.Focus = session;
        if (!app.Save())
        {
            widget.Focus = previous;
            return;
        }
        focusCompletionAnnounced = false;
        UpdateFocus();
        UpdateTimer();
    }

    void UpdateFocus(bool notify = true)
    {
        var session = CurrentFocus;
        int seconds = session.SecondsAt(DateTimeOffset.UtcNow);
        RenderFocus(session, seconds);
        if (seconds != 0 || session.EndsAt is null || focusCompletionAnnounced) return;
        focusCompletionAnnounced = true;
        if (notify) app.NotifyFocusFinished();
    }

    void RenderFocus(FocusSession session, int seconds)
    {
        focusDurationRow.Visibility = focusProgress.Visibility = widget.ShowStopwatch ? Visibility.Collapsed : Visibility.Visible;
        if (widget.ShowStopwatch)
        {
            var watch = CurrentStopwatch;
            long elapsed = watch.SecondsAt(DateTimeOffset.UtcNow);
            bool active = watch.StartedAt is not null;
            focusTime.Text = $"{elapsed / 3600:00}:{elapsed / 60 % 60:00}:{elapsed % 60:00}";
            focusStatus.Text = active ? "计时中" : elapsed > 0 ? "已暂停" : "准备开始";
            SetFocusActions(active ? "暂停" : elapsed > 0 ? "继续" : "开始", active || elapsed > 0);
            return;
        }
        bool running = session.EndsAt is not null && seconds > 0;
        bool ready = !running && !session.Paused && seconds == session.Minutes * 60;
        string action = running ? "暂停" : seconds == 0 ? "再来一轮" : ready ? "开始" : "继续";
        focusTime.Text = $"{seconds / 60:00}:{seconds % 60:00}";
        focusStatus.Text = running ? "专注中" : seconds == 0 ? "本轮已完成" : ready ? $"{session.Minutes} 分钟 · 准备开始" : "已暂停";
        focusProgress.Value = 1 - seconds / (session.Minutes * 60d);
        SetFocusActions(action, !ready);
        customFocus.IsEnabled = !running;
        customFocus.Background = session.Minutes is 15 or 25 or 45 ? Brushes.Transparent : palette.AccentFill;
        foreach (var (minutes, button) in focusPresets)
        {
            button.IsEnabled = !running;
            button.Background = minutes == session.Minutes ? palette.AccentFill : Brushes.Transparent;
            button.Foreground = minutes == session.Minutes ? palette.Accent : palette.Text;
        }
    }

    void SetFocusActions(string action, bool canReset)
    {
        focusToggle.Content = action;
        focusToggle.ToolTip = action;
        System.Windows.Automation.AutomationProperties.SetName(focusToggle, action);
        focusReset.IsEnabled = canReset;
    }
}
