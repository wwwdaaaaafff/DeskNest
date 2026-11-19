namespace DeskNest;

internal sealed partial class UtilityWindow
{
    TextBlock countdownValue = null!;

    Grid BuildCountdown()
    {
        var card = new Grid();
        var body = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = GlassLabel(widget.Countdown?.Name ?? "设置倒数日", 15, centered: true);
        body.Children.Add(title);
        countdownValue = GlassLabel("", 34, centered: true);
        countdownValue.FontFamily = DisplayDigits;
        countdownValue.FontWeight = FontWeights.SemiBold;
        body.Children.Add(countdownValue);
        if (widget.Countdown is { } item)
            body.Children.Add(GlassLabel(item.Date.ToString("yyyy年M月d日", Chinese), 12, true, true));
        var edit = palette.Button(body, "设置倒数日", glass: true);
        edit.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        edit.Click += (_, _) => EditCountdown();
        card.Children.Add(edit);
        UpdateCountdown();
        return card;
    }

    void UpdateCountdown()
    {
        if (widget.Countdown is not { } item) return;
        int remaining = item.Date.DayNumber - DateOnly.FromDateTime(DateTime.Today).DayNumber;
        countdownValue.Text = remaining switch
        {
            > 0 => $"{remaining} 天",
            0 => "就是今天",
            _ => $"已过 {-remaining} 天"
        };
    }

    void EditCountdown()
    {
        var previous = widget.Countdown;
        var name = Dialogs.Text(this, app.State.Dark, "设置倒数日", "事件名称", previous?.Name ?? "", 40);
        if (name is null) return;
        if (Dialogs.ChoosePlanDate(this, app.State.Dark, previous?.Date ?? DateOnly.FromDateTime(DateTime.Today)) is not { } date) return;
        widget.Countdown = new CountdownItem(name, date);
        if (app.Save()) Refresh();
        else widget.Countdown = previous;
    }
}
