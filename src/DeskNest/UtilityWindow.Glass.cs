using System.Windows.Controls.Primitives;

namespace DeskNest;

internal sealed partial class UtilityWindow
{
    static readonly FontFamily DisplayDigits = new("Bahnschrift SemiCondensed, Segoe UI");
    static readonly FontFamily QuoteFont = new("Georgia, SimSun, Microsoft YaHei UI");
    static readonly System.Globalization.ChineseLunisolarCalendar Lunar = new();

    Brush GlassInk => Palette.Brush(app.State.Dark ? "#F7F7F7" : "#171717");
    Brush GlassMuted => Palette.Brush(app.State.Dark ? "#D4D4D4" : "#484848");
    Brush GlassSheen => Palette.Brush(app.State.Dark ? "#24FFFFFF" : "#76FFFFFF");

    TextBlock GlassLabel(string text, double size, bool centered = false, bool muted = false)
    {
        var label = Label(text, size, centered, muted);
        label.Foreground = muted ? GlassMuted : GlassInk;
        return label;
    }

    Button GlassIcon(string glyph, string name)
    {
        var button = palette.Button(palette.Symbol(glyph, 12, GlassInk), name, glass: true);
        button.MinHeight = button.Height = 20;
        button.Width = 20;
        button.Padding = new Thickness(0);
        button.Background = GlassSheen;
        return button;
    }

    static string LunarDay(DateTime date)
    {
        if (date < Lunar.MinSupportedDateTime || date > Lunar.MaxSupportedDateTime) return "";
        string[] days = ["初一", "初二", "初三", "初四", "初五", "初六", "初七", "初八", "初九", "初十",
            "十一", "十二", "十三", "十四", "十五", "十六", "十七", "十八", "十九", "二十",
            "廿一", "廿二", "廿三", "廿四", "廿五", "廿六", "廿七", "廿八", "廿九", "三十"];
        return days[Lunar.GetDayOfMonth(date) - 1];
    }

    static string LunarDate(DateTime date)
    {
        string day = LunarDay(date);
        if (day.Length == 0) return "";
        string[] months = ["正", "二", "三", "四", "五", "六", "七", "八", "九", "十", "冬", "腊"];
        int month = Lunar.GetMonth(date);
        int leap = Lunar.GetLeapMonth(Lunar.GetYear(date));
        int index = leap > 0 && month >= leap ? month - 2 : month - 1;
        return $"  {(month == leap ? "闰" : "")}{months[index]}月{day}";
    }

    Grid BuildQuote()
    {
        var card = new Grid();
        bool hasQuote = !string.IsNullOrWhiteSpace(widget.Note);
        var quote = GlassLabel(hasQuote ? widget.Note! : "写一句喜欢的话", hasQuote ? 18 : 14,
            centered: true, muted: !hasQuote);
        quote.FontFamily = QuoteFont;
        quote.TextWrapping = TextWrapping.Wrap;
        quote.MaxHeight = 84;
        var edit = palette.Button(quote, "编辑这句话", glass: true);
        edit.VerticalAlignment = VerticalAlignment.Center;
        edit.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        edit.Margin = new Thickness(10, 10, 10, 4);
        edit.Click += (_, _) => EditQuote();
        card.Children.Add(edit);
        return card;
    }

    void EditQuote()
    {
        var value = Dialogs.Text(this, app.State.Dark, "编辑这句话", "一句话（最多 80 字）", widget.Note ?? "", 80);
        if (value is not null) SaveQuote(value);
    }

    void SaveQuote(string? value)
    {
        var previous = widget.Note;
        widget.Note = value;
        if (app.Save()) Refresh();
        else widget.Note = previous;
    }

    Grid BuildPlanner()
    {
        var card = new Grid();
        card.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(104) });
        card.ColumnDefinitions.Add(new ColumnDefinition());
        var day = new DockPanel { Margin = new Thickness(0, 9, 9, 1) };
        var date = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        var number = GlassLabel(selectedDate.Day.ToString(Chinese), 32);
        number.FontFamily = DisplayDigits;
        number.Margin = new Thickness(0, 0, 6, 0);
        date.Children.Add(number);
        var caption = GlassLabel(selectedDate.ToString("ddd", Chinese) + "\n" +
            LunarDay(selectedDate.ToDateTime(TimeOnly.MinValue)), 10, muted: true);
        date.Children.Add(caption);
        DockPanel.SetDock(date, Dock.Top);
        day.Children.Add(date);
        var add = GlassIcon("\uE710", "新增计划");
        add.HorizontalAlignment = HorizontalAlignment.Left;
        add.Click += (_, _) => AddPlan();
        DockPanel.SetDock(add, Dock.Bottom);
        day.Children.Add(add);
        day.Children.Add(BuildDayPlans());
        card.Children.Add(day);

        var month = new DockPanel { Margin = new Thickness(2, 0, 0, 0) };
        Grid.SetColumn(month, 1);
        card.Children.Add(month);
        var navigation = new DockPanel { Margin = new Thickness(0, 0, 24, 2) };
        var first = new DateOnly(selectedDate.Year, selectedDate.Month, 1);
        var previous = GlassIcon("\uE76B", "上个月");
        var next = GlassIcon("\uE76C", "下个月");
        previous.IsEnabled = first > DateOnly.MinValue;
        next.IsEnabled = first.Year != 9999 || first.Month != 12;
        previous.Click += (_, _) => SelectDate(selectedDate.AddMonths(-1));
        next.Click += (_, _) => SelectDate(selectedDate.AddMonths(1));
        DockPanel.SetDock(next, Dock.Right);
        navigation.Children.Add(previous);
        navigation.Children.Add(next);
        var monthPicker = palette.Button(GlassLabel(first.ToString("yyyy年M月", Chinese), 11), "打开日历", glass: true);
        monthPicker.Padding = new Thickness(0);
        monthPicker.MinHeight = 20;
        monthPicker.Click += (_, _) =>
        {
            if (Dialogs.ChoosePlanDate(this, app.State.Dark, selectedDate) is { } chosen) SelectDate(chosen);
        };
        navigation.Children.Add(monthPicker);
        DockPanel.SetDock(navigation, Dock.Top);
        month.Children.Add(navigation);
        var dates = new UniformGrid { Columns = 7, Rows = 7 };
        month.Children.Add(dates);
        foreach (char weekday in "日一二三四五六") dates.Children.Add(GlassLabel(weekday.ToString(), 10, true, true));
        for (int i = 0; i < (int)first.DayOfWeek; i++) dates.Children.Add(new Border());
        int count = DateTime.DaysInMonth(first.Year, first.Month);
        for (int i = 1; i <= count; i++)
        {
            var dateValue = new DateOnly(first.Year, first.Month, i);
            bool selected = dateValue == selectedDate;
            var digit = GlassLabel(i.ToString(Chinese), 10, true, !selected && dateValue != today);
            if (selected || dateValue == today) digit.FontWeight = FontWeights.SemiBold;
            if (widget.Plans.Any(plan => plan.Date == dateValue && !plan.Done)) digit.TextDecorations = TextDecorations.Underline;
            var hit = palette.Button(digit, dateValue.ToString("M月d日", Chinese), glass: true);
            hit.Padding = new Thickness(0);
            hit.MinHeight = 0;
            if (selected) hit.Background = Palette.Brush(app.State.Dark ? "#62FFFFFF" : "#50343434");
            else if (dateValue == today) hit.Background = GlassSheen;
            hit.Click += (_, _) => SelectDate(dateValue);
            dates.Children.Add(hit);
        }
        return card;
    }
}
