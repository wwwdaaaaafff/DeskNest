using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace DeskNest;

internal sealed class WidgetViewModel : ObservableObject
{
    string query = "";
    int page;
    public Group Group { get; }
    public RelayCommand Previous { get; }
    public RelayCommand Next { get; }
    public event Action? PageChanged;
    public bool Expanded { get; private set; }
    public bool IsMini => Group.Mode == WidgetMode.Mini && !Expanded;
    public bool IsPanel => Group.Mode == WidgetMode.Panel || Expanded;
    public bool IsCollapsed => Group.Collapsed && Group.Mode == WidgetMode.Card;
    public string Query => query;
    public int Total { get; private set; }
    public string PageLabel => PageCount > 1 ? $"{Total} 项  ·  {page + 1} / {PageCount}" : $"{Total} 项";
    public int PageCount { get; private set; } = 1;

    public WidgetViewModel(Group group)
    {
        Group = group;
        Previous = new RelayCommand(() => { page--; PageChanged?.Invoke(); }, () => page > 0);
        Next = new RelayCommand(() => { page++; PageChanged?.Invoke(); }, () => page + 1 < PageCount);
    }

    public void SetQuery(string value)
    {
        query = value;
        page = 0;
    }

    public void SetExpanded(bool value)
    {
        Expanded = value;
        SetQuery("");
    }

    public IReadOnlyList<Resource> ReadPage(int capacity)
    {
        var matches = GroupOperations.Browse(Group, query).ToList();
        Total = matches.Count;
        PageCount = Math.Max(1, (Total + capacity - 1) / capacity);
        page = Math.Clamp(page, 0, PageCount - 1);
        Previous.NotifyCanExecuteChanged();
        Next.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(PageLabel));
        return matches.Skip(page * capacity).Take(capacity).ToList();
    }
}

