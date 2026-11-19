namespace DeskNest;

internal sealed partial class UtilityWindow
{
    System.Windows.Threading.DispatcherTimer? noteSaveTimer;
    TextBlock? noteStatus;
    string noteDraft = "";
    bool noteSaveFailed;

    FrameworkElement BuildNotes()
    {
        var body = new DockPanel();
        noteStatus = Label("", 11, muted: true);
        noteStatus.Margin = new Thickness(0, 6, 0, 0);
        DockPanel.SetDock(noteStatus, Dock.Bottom);
        body.Children.Add(noteStatus);

        var editor = palette.TextBox(noteDraft);
        editor.AcceptsReturn = true;
        editor.TextWrapping = TextWrapping.Wrap;
        editor.VerticalContentAlignment = VerticalAlignment.Top;
        editor.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        editor.Padding = new Thickness(9, 8, 9, 8);
        editor.FontSize = 13;
        System.Windows.Automation.AutomationProperties.SetName(editor, "便签内容");
        var placeholder = Label("写点什么…", 13, muted: true);
        placeholder.VerticalAlignment = VerticalAlignment.Top;
        placeholder.IsHitTestVisible = false;
        placeholder.Margin = new Thickness(10, 9, 0, 0);
        placeholder.Visibility = noteDraft.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        editor.TextChanged += (_, _) =>
        {
            noteDraft = editor.Text;
            placeholder.Visibility = noteDraft.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            noteSaveFailed = false;
            UpdateNoteStatus();
            noteSaveTimer!.Stop();
            noteSaveTimer.Start();
        };
        editor.LostKeyboardFocus += (_, _) => FlushNote();
        editor.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.S || Keyboard.Modifiers != ModifierKeys.Control) return;
            FlushNote();
            e.Handled = true;
        };
        var field = new Grid();
        field.Children.Add(editor);
        field.Children.Add(placeholder);
        body.Children.Add(field);
        UpdateNoteStatus();
        return body;
    }

    void FlushNote()
    {
        noteSaveTimer!.Stop();
        var previous = widget.Note;
        if (noteDraft == (previous ?? "") || !app.State.Widgets.Contains(widget)) return;
        widget.Note = noteDraft.Length == 0 ? null : noteDraft;
        noteSaveFailed = !app.Save(reportFailure: false);
        if (noteSaveFailed) widget.Note = previous;
        UpdateNoteStatus();
    }

    void UpdateNoteStatus()
    {
        noteStatus!.Text = noteSaveFailed ? "保存失败，按 Ctrl+S 重试"
            : noteDraft != (widget.Note ?? "") ? "正在保存…"
            : noteDraft.Length == 0 ? "自动保存到本机" : "已保存到本机";
    }
}
