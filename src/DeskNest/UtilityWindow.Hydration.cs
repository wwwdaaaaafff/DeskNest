namespace DeskNest;

internal sealed partial class UtilityWindow
{
    TextBlock waterTotal = null!;
    TextBlock waterHint = null!;
    RectangleGeometry waterLevel = null!;
    HydrationState CurrentHydration => (widget.Hydration ?? new HydrationState())
        .ForDate(DateOnly.FromDateTime(DateTime.Today));

    FrameworkElement BuildHydration(Brush accent)
    {
        var body = new StackPanel();
        var summary = new DockPanel { Height = 112, Margin = new Thickness(0, 0, 0, 8) };
        var llama = new Canvas { Width = 105, Height = 112, Margin = new Thickness(0, 0, 10, 0) };
        var silhouette = Geometry.Parse("M13,55 Q7,48 8,43 Q12,39 19,52 Q27,47 42,48 L51,48 L57,28 L57,12 Q57,4 63,8 L69,16 L74,16 L77,7 Q82,2 85,8 L85,22 Q100,26 100,36 Q100,44 88,45 L78,44 L75,67 Q74,79 66,83 L66,101 Q66,106 60,106 L54,106 L52,88 L34,88 L31,105 L22,105 L22,83 Q10,78 13,55 Z");
        llama.Children.Add(new System.Windows.Shapes.Path { Data = silhouette, Fill = palette.Surface });
        waterLevel = new RectangleGeometry();
        var water = new Canvas { Width = 105, Height = 112, Clip = silhouette };
        water.Children.Add(new System.Windows.Shapes.Path
        {
            Data = waterLevel,
            Fill = new LinearGradientBrush(Color.FromRgb(51, 185, 179), Color.FromRgb(29, 125, 168), 90)
        });
        llama.Children.Add(water);
        llama.Children.Add(new System.Windows.Shapes.Path
        {
            Data = silhouette, Stroke = accent, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round
        });
        llama.Children.Add(new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M80,28 A1.7,1.7 0 1 0 80,31.4 A1.7,1.7 0 1 0 80,28 Z M90,38 Q93,41 97,38"),
            Fill = accent, Stroke = accent, StrokeThickness = 1.5
        });
        System.Windows.Automation.AutomationProperties.SetName(llama, "羊驼饮水进度");
        summary.Children.Add(llama);

        var stats = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        stats.Children.Add(Label("今日饮水", 12, muted: true));
        waterTotal = Label("", 26);
        waterTotal.FontWeight = FontWeights.SemiBold;
        waterTotal.Foreground = accent;
        stats.Children.Add(waterTotal);
        waterHint = Label("", 11, muted: true);
        waterHint.TextWrapping = TextWrapping.Wrap;
        stats.Children.Add(waterHint);
        summary.Children.Add(stats);
        body.Children.Add(summary);

        var drink = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
        foreach (int amount in new[] { 150, 250, 500 })
        {
            var add = palette.Button($"+{amount} mL", $"记录 {amount} 毫升", emphasized: amount == 250);
            add.Margin = new Thickness(2, 0, 2, 0);
            add.Click += (_, _) => RecordDrink(amount);
            drink.Children.Add(add);
        }
        body.Children.Add(drink);
        var controls = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var settings = palette.Button("目标", "设置饮水目标");
        settings.Click += (_, _) => ChangeWaterGoal();
        DockPanel.SetDock(settings, Dock.Right);
        controls.Children.Add(settings);
        var reminder = new ComboBox
        {
            MinHeight = 26, MaxWidth = 165, HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = "DeskNest 运行时发送托盘通知"
        };
        System.Windows.Automation.AutomationProperties.SetName(reminder, "喝水提醒间隔");
        int[] intervals = [0, 30, 60, 120];
        foreach (int minutes in intervals)
            reminder.Items.Add(minutes == 0 ? "提醒已关闭" : $"每 {minutes} 分钟提醒");
        reminder.SelectedIndex = Array.IndexOf(intervals, CurrentHydration.ReminderMinutes);
        reminder.SelectionChanged += (_, _) =>
        {
            if (reminder.SelectedIndex < 0) return;
            var state = CurrentHydration;
            int minutes = intervals[reminder.SelectedIndex];
            if (minutes == state.ReminderMinutes) return;
            if (!SaveHydration(state with { ReminderMinutes = minutes, NextReminder = NextDrinkReminder(minutes) }))
                reminder.SelectedIndex = Array.IndexOf(intervals, state.ReminderMinutes);
        };
        controls.Children.Add(reminder);
        body.Children.Add(controls);
        RenderHydration();
        return body;
    }

    void RenderHydration()
    {
        var water = CurrentHydration;
        double fill = Math.Clamp((double)water.TotalMl / water.GoalMl, 0, 1);
        waterLevel.Rect = new Rect(0, 112 * (1 - fill), 105, 112 * fill);
        waterTotal.Text = $"{water.TotalMl} mL";
        waterHint.Text = water.TotalMl >= water.GoalMl ? $"已达成 {water.GoalMl} mL 目标" : $"目标 {water.GoalMl} mL";
    }

    void RecordDrink(int amount)
    {
        var state = CurrentHydration;
        int total = Math.Min(100000, state.TotalMl + amount);
        if (total == state.TotalMl) return;
        SaveHydration(state with { TotalMl = total, LastDrinkMl = total - state.TotalMl,
            NextReminder = NextDrinkReminder(state.ReminderMinutes) });
    }

    void UndoDrink()
    {
        var state = CurrentHydration;
        if (state.LastDrinkMl > 0)
            SaveHydration(state with { TotalMl = state.TotalMl - state.LastDrinkMl, LastDrinkMl = 0 });
    }

    void ChangeWaterGoal()
    {
        var state = CurrentHydration;
        var value = Dialogs.Text(this, app.State.Dark, "饮水目标", "输入自定目标（mL）", state.GoalMl.ToString());
        if (value is null) return;
        if (int.TryParse(value, out int goal) && goal is >= 100 and <= 10000)
            SaveHydration(CurrentHydration with { GoalMl = goal });
        else MessageBox.Show(this, "请输入 100 到 10000 之间的整数。", "饮水目标");
    }

    bool SaveHydration(HydrationState state)
    {
        var previous = widget.Hydration;
        widget.Hydration = state;
        if (!app.Save()) { widget.Hydration = previous; return false; }
        RenderHydration();
        UpdateTimer();
        return true;
    }

    static DateTimeOffset? NextDrinkReminder(int minutes) =>
        minutes == 0 ? null : DateTimeOffset.UtcNow.AddMinutes(minutes);

    void UpdateHydration()
    {
        RenderHydration();
        var water = CurrentHydration;
        if (water.ReminderMinutes == 0 || water.TotalMl >= water.GoalMl) return;
        if (water.NextReminder is { } due && due > DateTimeOffset.UtcNow) return;
        widget.Hydration = water with { NextReminder = NextDrinkReminder(water.ReminderMinutes) };
        app.Save(reportFailure: false);
        if (water.NextReminder is not null) app.NotifyHydration();
    }
}
