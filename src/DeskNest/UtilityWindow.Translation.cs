using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace DeskNest;

internal sealed partial class UtilityWindow
{
    static readonly (string Name, string Code)[] Languages =
        [("简体中文", "zh-CN"), ("繁體中文", "zh-TW"), ("英语", "en"), ("日语", "ja"), ("韩语", "ko"),
         ("法语", "fr"), ("德语", "de"), ("西班牙语", "es"), ("俄语", "ru")];
    int translationFrom = 2;
    int translationTo;
    string translationDraft = "";
    string translationResult = "";
    string? translationMessage;
    CancellationTokenSource? translationRequest;
    TextBox translationOutput = null!;
    TextBlock translationStatus = null!;
    Button translationSubmit = null!;
    Button translationCopy = null!;

    FrameworkElement BuildTranslation()
    {
        var body = new StackPanel();
        var options = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var from = LanguagePicker("原文语言", translationFrom);
        from.Width = 106;
        options.Children.Add(from);
        var to = LanguagePicker("译文语言", translationTo);
        to.Width = 106;
        DockPanel.SetDock(to, Dock.Right);
        options.Children.Add(to);
        var swap = palette.IconButton("\uE8AB", "交换原文和译文语言");
        options.Children.Add(swap);
        body.Children.Add(options);

        var input = Editor(translationDraft, "待翻译文字", false);
        var field = new Grid();
        field.Children.Add(input);
        var placeholder = Label("输入或粘贴短句", 12, muted: true);
        placeholder.Margin = new Thickness(9, 6, 0, 0);
        placeholder.VerticalAlignment = VerticalAlignment.Top;
        placeholder.IsHitTestVisible = false;
        placeholder.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        field.Children.Add(placeholder);
        body.Children.Add(field);

        var actions = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
        var paste = palette.Button("粘贴", "粘贴原文");
        paste.Click += (_, _) =>
        {
            try { input.Text = Clipboard.GetText(); }
            catch (ExternalException) { TranslationFeedback("暂时无法读取剪贴板。"); }
        };
        actions.Children.Add(paste);
        translationSubmit = palette.Button("翻译", "翻译", emphasized: true);
        translationSubmit.Click += async (_, _) => await TranslateAsync();
        DockPanel.SetDock(translationSubmit, Dock.Right);
        actions.Children.Add(translationSubmit);
        translationCopy = palette.Button("复制译文", "复制译文");
        translationCopy.HorizontalAlignment = HorizontalAlignment.Center;
        translationCopy.Click += (_, _) =>
        {
            try { Clipboard.SetText(translationResult); TranslationFeedback("已复制译文"); }
            catch (ExternalException) { TranslationFeedback("暂时无法写入剪贴板。"); }
        };
        actions.Children.Add(translationCopy);
        body.Children.Add(actions);
        translationOutput = Editor(translationResult, "译文", true);
        body.Children.Add(translationOutput);
        translationStatus = Label("", 11, muted: true);
        translationStatus.Margin = new Thickness(0, 5, 0, 0);
        translationStatus.TextWrapping = TextWrapping.Wrap;
        body.Children.Add(translationStatus);

        input.TextChanged += (_, _) =>
        {
            translationDraft = input.Text;
            placeholder.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            TranslationInputChanged();
        };
        input.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.Control || !translationSubmit.IsEnabled) return;
            e.Handled = true;
            await TranslateAsync();
        };
        from.SelectionChanged += (_, _) => { translationFrom = from.SelectedIndex; TranslationInputChanged(); };
        to.SelectionChanged += (_, _) => { translationTo = to.SelectedIndex; TranslationInputChanged(); };
        swap.Click += (_, _) =>
        {
            (int source, int target) = (translationFrom, translationTo);
            string result = translationResult;
            from.SelectedIndex = target;
            to.SelectedIndex = source;
            if (result.Length > 0) input.Text = result;
        };
        RenderTranslation();
        return body;

        TextBox Editor(string value, string name, bool readOnly)
        {
            var box = palette.TextBox(value);
            box.AcceptsReturn = true;
            box.TextWrapping = TextWrapping.Wrap;
            box.IsReadOnly = readOnly;
            box.Height = 60;
            box.VerticalContentAlignment = VerticalAlignment.Top;
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            System.Windows.Automation.AutomationProperties.SetName(box, name);
            return box;
        }

        static ComboBox LanguagePicker(string name, int selected)
        {
            var box = new ComboBox { MinHeight = 25, ItemsSource = Languages.Select(language => language.Name).ToArray(),
                SelectedIndex = selected, ToolTip = name };
            System.Windows.Automation.AutomationProperties.SetName(box, name);
            return box;
        }
    }

    async Task TranslateAsync()
    {
        if (!translationSubmit.IsEnabled) return;
        using var request = new CancellationTokenSource();
        translationRequest = request;
        translationResult = "";
        translationMessage = "正在翻译…";
        RenderTranslation();
        try
        {
            var result = await app.Translation.TranslateAsync(translationDraft.Trim(), Languages[translationFrom].Code,
                Languages[translationTo].Code, request.Token);
            if (translationRequest == request)
            {
                translationResult = result;
                translationMessage = null;
            }
        }
        catch (InvalidDataException error)
        {
            if (translationRequest == request) translationMessage = error.Message;
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or JsonException or IOException)
        {
            if (translationRequest == request) translationMessage = "暂时无法获取翻译，请检查网络后重试。";
        }
        finally
        {
            if (translationRequest == request)
            {
                translationRequest = null;
                RenderTranslation();
            }
        }
    }

    void TranslationInputChanged()
    {
        CancelTranslation();
        translationResult = "";
        TranslationFeedback(null);
    }

    void CancelTranslation()
    {
        var request = translationRequest;
        if (request is null) return;
        translationRequest = null;
        request.Cancel();
        TranslationFeedback(null);
    }

    void TranslationFeedback(string? message)
    {
        translationMessage = message;
        RenderTranslation();
    }

    void RenderTranslation()
    {
        int bytes = Encoding.UTF8.GetByteCount(translationDraft.Trim());
        bool sameLanguage = translationFrom < 0 || translationTo < 0 || translationFrom == translationTo;
        translationOutput.Text = translationResult;
        translationSubmit.IsEnabled = translationRequest is null && bytes is > 0 and <= TranslationService.MaxBytes && !sameLanguage;
        translationCopy.IsEnabled = translationResult.Length > 0;
        translationStatus.Text = translationMessage ?? (sameLanguage ? "请选择不同的语言。" :
            bytes > TranslationService.MaxBytes ? $"短句上限 {TranslationService.MaxBytes} 字节，当前 {bytes} 字节。" :
            "原文将发送给 Google 翻译，失败时使用 MyMemory。");
    }
}
