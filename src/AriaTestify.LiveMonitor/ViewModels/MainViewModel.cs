using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Data;
using AriaTestify.Core.Models;

namespace AriaTestify.LiveMonitor.ViewModels;

public sealed class MainViewModel : INotifyPropertyChanged
{
    private string _statusText = "Stopped";
    private string _companionStatusText = "Browser companion: waiting for a test page";
    private string _searchText = "";
    private string _selectedMethodFilter = "All methods";
    private AnnouncementRecord? _selectedAnnouncement;

    public MainViewModel()
    {
        AnnouncementsView = CollectionViewSource.GetDefaultView(Announcements);
        AnnouncementsView.Filter = Filter;
    }

    public ObservableCollection<AnnouncementRecord> Announcements { get; } = [];
    public ICollectionView AnnouncementsView { get; }
    public IReadOnlyList<string> MethodFilters { get; } = ["All methods", "ariaNotify / notification", "Live regions"];

    public string StatusText { get => _statusText; set => Set(ref _statusText, value); }
    public string CompanionStatusText { get => _companionStatusText; set => Set(ref _companionStatusText, value); }
    public string CountText => $"{Announcements.Count} captured";

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (Set(ref _searchText, value)) AnnouncementsView.Refresh();
        }
    }

    public string SelectedMethodFilter
    {
        get => _selectedMethodFilter;
        set
        {
            if (Set(ref _selectedMethodFilter, value)) AnnouncementsView.Refresh();
        }
    }

    public AnnouncementRecord? SelectedAnnouncement
    {
        get => _selectedAnnouncement;
        set => Set(ref _selectedAnnouncement, value);
    }

    public void Add(AnnouncementRecord record)
    {
        Announcements.Insert(0, record);
        SelectedAnnouncement = record;
        OnPropertyChanged(nameof(CountText));
    }

    public void Clear()
    {
        Announcements.Clear();
        SelectedAnnouncement = null;
        OnPropertyChanged(nameof(CountText));
    }

    private bool Filter(object item)
    {
        if (item is not AnnouncementRecord record) return false;
        if (SelectedMethodFilter == "ariaNotify / notification" &&
            !record.Method.Contains("notify", StringComparison.OrdinalIgnoreCase) &&
            !record.EventName.Contains("Notification", StringComparison.OrdinalIgnoreCase)) return false;
        if (SelectedMethodFilter == "Live regions" &&
            !record.Method.Contains("live", StringComparison.OrdinalIgnoreCase) &&
            !record.EventName.Contains("LiveRegion", StringComparison.OrdinalIgnoreCase)) return false;
        if (string.IsNullOrWhiteSpace(SearchText)) return true;
        var haystack = string.Join(' ', record.Method, record.Message, record.MessageSource, record.SourceName, record.SourceAutomationId,
            record.TriggerEvent, record.TriggerElement, record.SourceProcessName, record.Url, record.SourceDom);
        return haystack.Contains(SearchText, StringComparison.OrdinalIgnoreCase);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }
    private void OnPropertyChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}
