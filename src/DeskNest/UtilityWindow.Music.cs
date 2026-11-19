using System.Runtime.InteropServices;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace DeskNest;

internal sealed partial class UtilityWindow
{
    GlobalSystemMediaTransportControlsSessionManager? mediaManager;
    GlobalSystemMediaTransportControlsSession? mediaSession;
    bool mediaBusy;
    bool mediaClosed;
    bool mediaDirty = true;
    bool updatingSeek;
    string mediaTitle = "";
    string mediaArtist = "";
    ImageSource? mediaArtwork;
    TextBlock trackTitle = null!;
    TextBlock trackDetail = null!;
    TextBlock trackElapsed = null!;
    TextBlock trackDuration = null!;
    Image trackArtwork = null!;
    Slider musicSeek = null!;
    Button musicPlay = null!;
    Button musicPrevious = null!;
    Button musicNext = null!;
    DateTimeOffset mediaRetryAt;

    Grid BuildMusic()
    {
        var card = new Grid();
        var body = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 3, 0) };
        card.Children.Add(body);
        var track = new DockPanel { Margin = new Thickness(0, 0, 0, 9) };
        var art = new Grid();
        art.Children.Add(palette.Symbol("\uE8D6", 24, GlassMuted));
        trackArtwork = new Image { Stretch = Stretch.UniformToFill };
        art.Children.Add(trackArtwork);
        art.Clip = new RectangleGeometry(new Rect(0, 0, 58, 58), 10, 10);
        track.Children.Add(new Border { Width = 58, Height = 58, CornerRadius = new CornerRadius(10),
            Background = GlassSheen, Margin = new Thickness(0, 0, 11, 0), Child = art });
        var details = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        trackTitle = GlassLabel("", 17);
        trackTitle.FontWeight = FontWeights.SemiBold;
        trackDetail = GlassLabel("", 11, muted: true);
        trackDetail.Margin = new Thickness(0, 4, 0, 0);
        details.Children.Add(trackTitle);
        details.Children.Add(trackDetail);
        track.Children.Add(details);
        body.Children.Add(track);

        musicSeek = new Slider { Minimum = 0, Maximum = 1, Foreground = GlassInk, IsMoveToPointEnabled = true };
        System.Windows.Automation.AutomationProperties.SetName(musicSeek, "播放进度");
        musicSeek.ValueChanged += async (_, _) =>
        {
            if (!updatingSeek && !musicSeek.IsMouseCaptureWithin && musicSeek.IsEnabled) await SeekMediaAsync();
        };
        musicSeek.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(async (_, e) =>
        {
            if (!e.Canceled && musicSeek.IsEnabled) await SeekMediaAsync();
        }));
        body.Children.Add(musicSeek);
        var times = new DockPanel();
        trackElapsed = GlassLabel("", 10, muted: true);
        trackDuration = GlassLabel("", 10, muted: true);
        trackDuration.HorizontalAlignment = HorizontalAlignment.Right;
        times.Children.Add(trackElapsed);
        times.Children.Add(trackDuration);
        body.Children.Add(times);

        var controls = new UniformGrid { Columns = 3, Margin = new Thickness(0, 6, 0, 0) };
        musicPrevious = MediaButton("\uE892", "上一首", async session => await session.TrySkipPreviousAsync());
        musicPlay = MediaButton("\uE768", "播放", ToggleSystemMediaAsync);
        musicNext = MediaButton("\uE893", "下一首", async session => await session.TrySkipNextAsync());
        controls.Children.Add(musicPrevious);
        controls.Children.Add(musicPlay);
        controls.Children.Add(musicNext);
        body.Children.Add(controls);
        RenderMedia();
        return card;
    }

    Button MediaButton(string glyph, string label, Func<GlobalSystemMediaTransportControlsSession, Task<bool>> action)
    {
        var button = palette.Button(palette.Symbol(glyph, 16, GlassInk), label, glass: true);
        button.Click += async (_, _) => await RunMediaActionAsync(action);
        return button;
    }

    static async Task<bool> ToggleSystemMediaAsync(GlobalSystemMediaTransportControlsSession session)
    {
        var info = session.GetPlaybackInfo();
        if (info.Controls.IsPlayPauseToggleEnabled) return await session.TryTogglePlayPauseAsync();
        return info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
            ? await session.TryPauseAsync() : await session.TryPlayAsync();
    }

    Task SeekMediaAsync()
    {
        long position = TimeSpan.FromSeconds(musicSeek.Value).Ticks;
        return RunMediaActionAsync(async session => await session.TryChangePlaybackPositionAsync(position));
    }

    async Task RunMediaActionAsync(Func<GlobalSystemMediaTransportControlsSession, Task<bool>> action)
    {
        if (mediaSession is not { } session) return;
        try { await action(session); }
        catch (Exception error) when (error is COMException or InvalidOperationException or UnauthorizedAccessException) { }
        await UpdateMediaAsync();
    }

    async Task UpdateMediaAsync()
    {
        if (app.IsSmokeTest || mediaClosed || mediaBusy || !IsVisible || DateTimeOffset.UtcNow < mediaRetryAt) return;
        mediaBusy = true;
        try
        {
            mediaManager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (mediaClosed) return;
            var session = mediaManager.GetCurrentSession();
            if (!Equals(mediaSession, session))
            {
                DetachMediaSession();
                mediaSession = session;
                mediaTitle = mediaArtist = "";
                mediaArtwork = null;
                mediaDirty = true;
                if (session is not null) session.MediaPropertiesChanged += MediaPropertiesChanged;
            }
            if (session is not null && mediaDirty)
            {
                mediaDirty = false;
                var properties = await session.TryGetMediaPropertiesAsync();
                if (mediaClosed) return;
                mediaTitle = properties.Title;
                mediaArtist = string.IsNullOrWhiteSpace(properties.Artist) ? properties.AlbumTitle : properties.Artist;
                mediaArtwork = await ReadArtworkAsync(properties.Thumbnail);
            }
            if (!mediaClosed) RenderMedia();
        }
        catch (Exception error) when (error is COMException or InvalidOperationException or UnauthorizedAccessException or TypeLoadException)
        {
            mediaDirty = true;
            mediaRetryAt = DateTimeOffset.UtcNow.AddSeconds(3);
            if (!mediaClosed && mediaSession is null) trackDetail.Text = "暂时无法读取系统播放";
        }
        finally { mediaBusy = false; }
    }

    void MediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs _) =>
        Dispatcher.BeginInvoke(new Action(() => { if (Equals(sender, mediaSession)) mediaDirty = true; }));

    void DetachMediaSession()
    {
        if (mediaSession is not null) mediaSession.MediaPropertiesChanged -= MediaPropertiesChanged;
        mediaSession = null;
    }

    static async Task<ImageSource?> ReadArtworkAsync(IRandomAccessStreamReference? thumbnail)
    {
        if (thumbnail is null) return null;
        try
        {
            using var source = await thumbnail.OpenReadAsync();
            if (source.Size is 0 or > 8 * 1024 * 1024) return null;
            using var stream = source.AsStreamForRead();
            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = stream;
            image.DecodePixelWidth = 192;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception error) when (error is IOException or NotSupportedException or COMException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    void RenderMedia()
    {
        var info = mediaSession?.GetPlaybackInfo();
        var controls = info?.Controls;
        var timeline = mediaSession?.GetTimelineProperties();
        bool playing = info?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        trackTitle.Text = mediaSession is null ? "暂无播放" : string.IsNullOrWhiteSpace(mediaTitle) ? "正在播放" : mediaTitle;
        trackTitle.ToolTip = mediaTitle;
        trackDetail.Text = mediaSession is null ? "" : string.IsNullOrWhiteSpace(mediaArtist)
            ? Path.GetFileNameWithoutExtension(mediaSession.SourceAppUserModelId) : mediaArtist;
        trackArtwork.Source = mediaArtwork;
        musicPrevious.IsEnabled = controls?.IsPreviousEnabled == true;
        musicNext.IsEnabled = controls?.IsNextEnabled == true;
        musicPlay.IsEnabled = controls?.IsPlayPauseToggleEnabled == true ||
            (playing ? controls?.IsPauseEnabled : controls?.IsPlayEnabled) == true;
        string action = playing ? "暂停" : "播放";
        musicPlay.Content = palette.Symbol(playing ? "\uE769" : "\uE768", 19, GlassInk);
        musicPlay.ToolTip = action;
        System.Windows.Automation.AutomationProperties.SetName(musicPlay, action);

        var start = timeline?.StartTime ?? TimeSpan.Zero;
        var end = timeline?.EndTime ?? TimeSpan.Zero;
        var position = timeline?.Position ?? TimeSpan.Zero;
        if (timeline is not null && playing)
            position += TimeSpan.FromSeconds(Math.Max(0, (DateTimeOffset.UtcNow - timeline.LastUpdatedTime).TotalSeconds)
                * (info!.PlaybackRate ?? 1));
        updatingSeek = true;
        if (!musicSeek.IsMouseCaptureWithin)
        {
            musicSeek.Minimum = Math.Max(0, start.TotalSeconds);
            musicSeek.Maximum = Math.Max(musicSeek.Minimum + .01, end.TotalSeconds);
            musicSeek.Value = position.TotalSeconds;
        }
        musicSeek.IsEnabled = end > start && controls?.IsPlaybackPositionEnabled == true;
        updatingSeek = false;
        trackElapsed.Text = end > start ? Format(Math.Clamp(musicSeek.Value - start.TotalSeconds, 0, (end - start).TotalSeconds)) : "";
        trackDuration.Text = end > start ? Format((end - start).TotalSeconds) : "";

        static string Format(double seconds) => $"{(int)(seconds / 60)}:{(int)seconds % 60:00}";
    }
}
