using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace DeskNest;

internal sealed partial class UtilityWindow
{
    static readonly string[] FishStages = ["小鱼苗", "幼鱼", "成鱼"];
    static readonly string[] FishAppearances = ["金鱼", "蓝斗鱼", "粉色锦鲤"];
    int selectedFish;
    IReadOnlyList<AquariumState> Fish => [widget.Aquarium ?? new AquariumState(), .. widget.AdditionalFish ?? []];
    AquariumState CurrentFish => Fish[selectedFish];
    Button feedFish = null!;
    TextBlock fishStatus = null!;
    Canvas aquarium = null!;
    readonly List<ScaleTransform> fishGrowth = [];

    FrameworkElement BuildAquarium()
    {
        var body = new StackPanel();
        aquarium = new Canvas { Width = 268, Height = 146, ClipToBounds = true };
        aquarium.Background = new LinearGradientBrush(Color.FromRgb(35, 111, 142), Color.FromRgb(12, 52, 80), 90);
        var sand = new System.Windows.Shapes.Path
        {
            Fill = Palette.Brush("#496D75"),
            Data = Geometry.Parse("M0,130 C58,108 105,143 170,126 S230,128 268,118 L268,146 L0,146 Z")
        };
        aquarium.Children.Add(sand);
        aquarium.Children.Add(new System.Windows.Shapes.Path
        {
            Stroke = Palette.Brush("#71C6B5"), StrokeThickness = 2.4, StrokeStartLineCap = PenLineCap.Round,
            Data = Geometry.Parse("M21,133 Q31,119 20,100 M24,134 Q19,124 13,121 M24,134 Q32,130 37,115 M226,136 Q211,118 224,94 M226,136 Q223,114 239,108 M226,136 Q232,123 247,121")
        });

        fishGrowth.Clear();
        var fish = Fish;
        for (int i = 0; i < fish.Count; i++) AddFishVisual(fish[i], i);
        var bubbles = new Canvas { IsHitTestVisible = false };
        for (int i = 0; i < 5; i++)
        {
            int size = 4 + i % 3 * 2;
            var bubble = new Ellipse { Width = size, Height = size, Stroke = Palette.Brush("#8DCBDE"), Opacity = .55 };
            Canvas.SetLeft(bubble, 17 + i * 49);
            Canvas.SetTop(bubble, 25 + (i * 29) % 91);
            bubbles.Children.Add(bubble);
        }
        aquarium.Children.Insert(1, bubbles);
        var view = new Border { CornerRadius = new CornerRadius(11), ClipToBounds = true,
            Child = new Viewbox { Stretch = Stretch.UniformToFill, Child = aquarium }, Height = 146 };
        view.Clip = new RectangleGeometry(new Rect(0, 0, 268, 146), 11, 11);
        view.SizeChanged += (_, _) => view.Clip = new RectangleGeometry(new Rect(view.RenderSize), 11, 11);
        body.Children.Add(view);

        var actions = new DockPanel { Margin = new Thickness(0, 9, 0, 0) };
        feedFish = palette.Button("喂食", "喂食", emphasized: true);
        feedFish.Click += (_, _) => FeedFish();
        DockPanel.SetDock(feedFish, Dock.Right);
        actions.Children.Add(feedFish);
        fishStatus = Label("", 12, muted: true);
        fishStatus.Margin = new Thickness(0, 0, 8, 0);
        actions.Children.Add(fishStatus);
        body.Children.Add(actions);
        RenderAquarium();
        return body;
    }

    void AddFishVisual(AquariumState state, int index)
    {
        var (bodyColor, tailColor, tailShape) = state.Appearance switch
        {
            "蓝斗鱼" => ("#A7DDFA", "#516DD8", "M24,17 Q12,5 1,3 Q9,19 1,33 Q17,31 24,22 Z"),
            "粉色锦鲤" => ("#FFE1E9", "#E978A0", "M24,17 Q11,13 3,8 L10,20 L3,29 Q15,29 24,22 Z"),
            _ => ("#FFDE90", "#F68F75", "M23,17 Q12,16 4,7 Q3,17 9,21 Q4,25 5,31 Q17,28 23,22 Z")
        };
        var fish = new Canvas { Width = 64, Height = 36, RenderTransformOrigin = new Point(.5, .5) };
        var growth = new ScaleTransform();
        fishGrowth.Add(growth);
        var face = new ScaleTransform();
        fish.RenderTransform = new TransformGroup { Children = [growth, face] };
        fish.Children.Add(new System.Windows.Shapes.Path
        {
            Fill = Palette.Brush(tailColor),
            Data = Geometry.Parse(tailShape)
        });
        fish.Children.Add(new System.Windows.Shapes.Path
        {
            Fill = new LinearGradientBrush(Palette.Brush(bodyColor).Color, Palette.Brush(tailColor).Color, 75),
            Data = Geometry.Parse("M17,19 C22,4 42,2 54,10 Q65,18 56,25 Q39,39 17,19 Z")
        });
        fish.Children.Add(new System.Windows.Shapes.Path
        {
            Fill = Palette.Brush(tailColor),
            Data = Geometry.Parse("M31,19 Q40,16 40,20 Q35,29 31,24 Z")
        });
        var eye = new Ellipse { Width = 4, Height = 4, Fill = Palette.Brush("#252B41") };
        Canvas.SetLeft(eye, 49);
        Canvas.SetTop(eye, 13);
        fish.Children.Add(eye);
        aquarium.Children.Add(fish);

        void AnimateFish(bool visible)
        {
            var swim = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
            swim.BeginTime = TimeSpan.FromSeconds(index * .37);
            swim.KeyFrames.Add(new EasingDoubleKeyFrame(22, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            swim.KeyFrames.Add(new EasingDoubleKeyFrame(180, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(6)), new SineEase()));
            swim.KeyFrames.Add(new EasingDoubleKeyFrame(22, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(12)), new SineEase()));
            var turn = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever, Duration = TimeSpan.FromSeconds(12) };
            turn.BeginTime = swim.BeginTime;
            turn.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            turn.KeyFrames.Add(new DiscreteDoubleKeyFrame(-1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(6))));
            Canvas.SetLeft(fish, 102);
            double depth = 27 + index * 15;
            Canvas.SetTop(fish, depth);
            fish.BeginAnimation(Canvas.LeftProperty, visible ? swim : null);
            fish.BeginAnimation(Canvas.TopProperty, visible ? new DoubleAnimation(depth - 6, depth + 6, TimeSpan.FromSeconds(3))
            {
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            } : null);

            face.BeginAnimation(ScaleTransform.ScaleXProperty, visible ? turn : null);
        }

        fish.IsVisibleChanged += (_, e) => AnimateFish((bool)e.NewValue && SystemParameters.ClientAreaAnimation);
    }

    void AddAquariumMenu(ContextMenu menu)
    {
        if (Fish.Count < 6) AddMenu(menu, "添加一条鱼…", AddAquariumFish);
        var select = new MenuItem { Header = "选择要照顾的鱼" };
        var fish = Fish;
        for (int i = 0; i < fish.Count; i++)
        {
            int index = i;
            var entry = new MenuItem { Header = $"{fish[i].Name} · {fish[i].Appearance}", IsChecked = i == selectedFish };
            entry.Click += (_, _) => { selectedFish = index; Refresh(); };
            select.Items.Add(entry);
        }
        menu.Items.Add(select);
        AddMenu(menu, "给当前小鱼改名…", RenameFish);
        var appearance = new MenuItem { Header = "当前小鱼外观" };
        foreach (var style in FishAppearances)
            AddMenu(appearance, style, () => { if (SaveFish(CurrentFish with { Appearance = style })) Refresh(); });
        menu.Items.Add(appearance);
    }

    void AddAquariumFish()
    {
        var name = Dialogs.Text(this, app.State.Dark, "添加一条鱼", "小鱼的名字", "", 12);
        if (name is null) return;
        var previous = widget.AdditionalFish;
        widget.AdditionalFish = [.. previous ?? [], new AquariumState(name, Appearance: FishAppearances[Fish.Count % FishAppearances.Length])];
        if (!app.Save()) { widget.AdditionalFish = previous; return; }
        selectedFish = widget.AdditionalFish.Count;
        Refresh();
    }

    void RenderAquarium()
    {
        var fish = CurrentFish;
        var all = Fish;
        for (int i = 0; i < all.Count; i++)
            fishGrowth[i].ScaleX = fishGrowth[i].ScaleY = .68 + all[i].Stage * .16;
        feedFish.IsEnabled = fish.CanFeed(DateTimeOffset.UtcNow);
        fishStatus.Text = $"{fish.Name} · {FishStages[fish.Stage]}";
        feedFish.Content = feedFish.IsEnabled ? "喂食" : "已喂食";
        feedFish.ToolTip = feedFish.IsEnabled ? "喂食" : "喂食后休息 5 分钟";
        ToolTipService.SetShowOnDisabled(feedFish, true);
    }

    void FeedFish()
    {
        var state = CurrentFish;
        var now = DateTimeOffset.UtcNow;
        if (!state.CanFeed(now) || !SaveFish(state with { Meals = Math.Min(state.Meals + 1, 100000), LastFed = now })) return;
        for (int i = 0; i < 4; i++)
        {
            var food = new Ellipse { Width = 4, Height = 4, Fill = Palette.Brush("#FFDC9D") };
            Canvas.SetLeft(food, 104 + i * 17);
            aquarium.Children.Add(food);
            var sink = new DoubleAnimation(12, 102 + i * 3, TimeSpan.FromSeconds(1.1 + i * .12));
            var tank = aquarium;
            sink.Completed += (_, _) => tank.Children.Remove(food);
            food.BeginAnimation(Canvas.TopProperty, sink);
        }
    }

    void RenameFish()
    {
        var state = CurrentFish;
        var name = Dialogs.Text(this, app.State.Dark, "给小鱼改名", "小鱼的名字（最多 12 个字符）", state.Name, 12);
        if (name is null) return;
        if (SaveFish(CurrentFish with { Name = name })) Refresh();
    }

    bool SaveFish(AquariumState state)
    {
        var previous = widget.Aquarium;
        var others = widget.AdditionalFish;
        if (selectedFish == 0) widget.Aquarium = state;
        else
        {
            widget.AdditionalFish = others!.ToList();
            widget.AdditionalFish[selectedFish - 1] = state;
        }
        if (!app.Save())
        {
            widget.Aquarium = previous;
            widget.AdditionalFish = others;
            return false;
        }
        RenderAquarium();
        return true;
    }
}
