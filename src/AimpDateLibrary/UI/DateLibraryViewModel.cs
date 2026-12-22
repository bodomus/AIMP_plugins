using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using AimpDateLibrary.Models;
using AimpDateLibrary.Services;

namespace AimpDateLibrary.UI;

/// <summary>
/// Элемент выбора типа даты для выпадающего списка UI.
/// </summary>
public sealed class DateModeOption
{
    public DateModeOption(DateFilterMode mode, string title)
    {
        Mode = mode;
        Title = title;
    }

    public DateFilterMode Mode { get; }

    public string Title { get; }

    public override string ToString() => Title;
}

/// <summary>
/// Модель представления окна «Библиотека по дате».
/// </summary>
public sealed class DateLibraryViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly Func<bool, AimpLibrarySnapshot> _libraryCollector;
    private readonly DateLibraryFilterService _filterService;
    private readonly IPlaylistLauncher _playlistLauncher;

    private DateTime? _selectedDate = DateTime.Today;
    private DateModeOption _selectedDateMode;
    private bool _includeLoadedPlaylists;
    private bool _isLoading;
    private bool _hasLoadedOnce;
    private int _selectedTracksCount;
    private string _statusMessage = "Выберите дату и нажмите «Загрузить».";
    private string _sourceInfoText = string.Empty;
    private CancellationTokenSource? _loadCts;

    public DateLibraryViewModel(
        Func<bool, AimpLibrarySnapshot> libraryCollector,
        DateLibraryFilterService filterService,
        IPlaylistLauncher playlistLauncher)
    {
        _libraryCollector = libraryCollector ?? throw new ArgumentNullException(nameof(libraryCollector));
        _filterService = filterService ?? throw new ArgumentNullException(nameof(filterService));
        _playlistLauncher = playlistLauncher ?? throw new ArgumentNullException(nameof(playlistLauncher));

        DateModeOptions = new[]
        {
            new DateModeOption(DateFilterMode.LastWriteTime, "Дата изменения на диске"),
            new DateModeOption(DateFilterMode.CreationTime, "Дата создания на диске")
        };
        _selectedDateMode = DateModeOptions[0];

        Folders = new ObservableCollection<LibraryTreeNode>();

        LoadCommand = new RelayCommand(async () => await LoadAsync(), () => !IsLoading && SelectedDate.HasValue);
        PlayCommand = new RelayCommand(PlaySelected, () => CanPlay);
        SelectAllCommand = new RelayCommand(() => SetAllChecked(true), () => !IsLoading && Folders.Count > 0);
        UnselectAllCommand = new RelayCommand(() => SetAllChecked(false), () => !IsLoading && Folders.Count > 0);
        ExpandAllCommand = new RelayCommand(() => SetAllExpanded(true), () => Folders.Count > 0);
        CollapseAllCommand = new RelayCommand(() => SetAllExpanded(false), () => Folders.Count > 0);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<DateModeOption> DateModeOptions { get; }

    public ObservableCollection<LibraryTreeNode> Folders { get; }

    public RelayCommand LoadCommand { get; }

    public RelayCommand PlayCommand { get; }

    public RelayCommand SelectAllCommand { get; }

    public RelayCommand UnselectAllCommand { get; }

    public RelayCommand ExpandAllCommand { get; }

    public RelayCommand CollapseAllCommand { get; }

    public DateTime? SelectedDate
    {
        get => _selectedDate;
        set
        {
            if (_selectedDate == value)
            {
                return;
            }

            _selectedDate = value;
            OnPropertyChanged();
            LoadCommand.RaiseCanExecuteChanged();
        }
    }

    public DateModeOption SelectedDateMode
    {
        get => _selectedDateMode;
        set
        {
            if (_selectedDateMode == value || value == null)
            {
                return;
            }

            _selectedDateMode = value;
            OnPropertyChanged();
        }
    }

    public bool IncludeLoadedPlaylists
    {
        get => _includeLoadedPlaylists;
        set
        {
            if (_includeLoadedPlaylists == value)
            {
                return;
            }

            _includeLoadedPlaylists = value;
            OnPropertyChanged();
        }
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (_isLoading == value)
            {
                return;
            }

            _isLoading = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowEmptyState));
            UpdateCommandStates();
        }
    }

    public bool ShowEmptyState => !IsLoading && Folders.Count == 0;

    public string EmptyStateText => _hasLoadedOnce
        ? "За выбранную дату не найдено зарегистрированных файлов или папок."
        : "Укажите дату выше и нажмите «Загрузить», чтобы показать файлы и папки из фонотеки AIMP.";

    public int SelectedTracksCount
    {
        get => _selectedTracksCount;
        private set
        {
            if (_selectedTracksCount == value)
            {
                return;
            }

            _selectedTracksCount = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanPlay));
            OnPropertyChanged(nameof(PlayButtonText));
            PlayCommand.RaiseCanExecuteChanged();
        }
    }

    public bool CanPlay => !IsLoading && SelectedTracksCount > 0;

    public string PlayButtonText => SelectedTracksCount > 0
        ? $"▶ Проиграть ({SelectedTracksCount})"
        : "▶ Проиграть";

    public string StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (_statusMessage == value)
            {
                return;
            }

            _statusMessage = value;
            OnPropertyChanged();
        }
    }

    public string SourceInfoText
    {
        get => _sourceInfoText;
        private set
        {
            if (_sourceInfoText == value)
            {
                return;
            }

            _sourceInfoText = value;
            OnPropertyChanged();
        }
    }

    public async Task LoadAsync()
    {
        if (!SelectedDate.HasValue)
        {
            StatusMessage = "Укажите корректную дату для поиска.";
            return;
        }

        CancelPendingLoad();
        _loadCts = new CancellationTokenSource();
        CancellationToken ct = _loadCts.Token;

        DateTime targetDate = SelectedDate.Value.Date;
        DateFilterMode mode = SelectedDateMode.Mode;
        bool includePlaylists = IncludeLoadedPlaylists;

        IsLoading = true;
        StatusMessage = $"Чтение фонотеки и проверка дат на диске за {targetDate:dd.MM.yyyy}...";

        try
        {
            // Чтение API AIMP выполняем на текущем (главном UI) потоке AIMP.
            AimpLibrarySnapshot snapshot = _libraryCollector(includePlaylists);
            SourceInfoText = BuildSourceInfo(snapshot);

            if (snapshot.FilePaths.Count == 0)
            {
                ReplaceFolders(Array.Empty<LibraryTreeNode>());
                _hasLoadedOnce = true;
                OnPropertyChanged(nameof(EmptyStateText));
                StatusMessage = "В фонотеке AIMP не найдено зарегистрированных файлов. Добавьте музыку в фонотеку или включите учёт открытых плейлистов.";
                return;
            }

            // Проверка дат файлов и папок на диске — в фоновом потоке, чтобы AIMP не зависал.
            DateFilterResult result = await Task.Run(
                () => _filterService.FilterByDate(snapshot.FilePaths, targetDate, mode, ct),
                ct);

            ct.ThrowIfCancellationRequested();

            ReplaceFolders(result.RootFolders);
            _hasLoadedOnce = true;
            OnPropertyChanged(nameof(EmptyStateText));

            if (result.RootFolders.Count == 0)
            {
                StatusMessage = $"За {targetDate:dd.MM.yyyy} совпадений не найдено (проверено {result.TotalRegisteredFiles} зарегистрированных файлов).";
            }
            else
            {
                StatusMessage =
                    $"За {targetDate:dd.MM.yyyy} найдено: {result.MatchedFoldersCount} папок, {result.MatchedFilesCount} файлов " +
                    $"(из {result.TotalRegisteredFiles} в библиотеке). Выбрано: {SelectedTracksCount}.";
            }
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Загрузка отменена.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка при загрузке библиотеки: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    public void PlaySelected()
    {
        var selectedPaths = GetSelectedPaths();
        if (selectedPaths.Count == 0)
        {
            StatusMessage = "Выберите хотя бы один файл или папку для воспроизведения.";
            return;
        }

        string dateLabel = SelectedDate.HasValue
            ? SelectedDate.Value.ToString("dd.MM.yyyy")
            : DateTime.Today.ToString("dd.MM.yyyy");
        string playlistName = $"Библиотека за {dateLabel}";

        var result = _playlistLauncher.CreatePlaylistAndPlay(playlistName, selectedPaths);
        StatusMessage = result.Success
            ? $"Создан плейлист «{result.PlaylistName}» ({result.AddedCount} треков), воспроизведение запущено."
            : result.ErrorMessage ?? "Не удалось запустить воспроизведение.";
    }

    public IReadOnlyList<string> GetSelectedPaths()
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var folder in Folders)
        {
            foreach (var path in folder.GetSelectedPaths())
            {
                if (seen.Add(path))
                {
                    result.Add(path);
                }
            }
        }

        return result;
    }

    public void CancelPendingLoad()
    {
        if (_loadCts != null)
        {
            try
            {
                _loadCts.Cancel();
            }
            catch
            {
                // Игнорируем.
            }

            _loadCts.Dispose();
            _loadCts = null;
        }
    }

    public void Dispose()
    {
        CancelPendingLoad();
        DetachFolderHandlers();
    }

    private void ReplaceFolders(IReadOnlyList<LibraryTreeNode> newFolders)
    {
        DetachFolderHandlers();
        Folders.Clear();

        foreach (var folder in newFolders)
        {
            folder.SelectionChanged += OnFolderSelectionChanged;
            Folders.Add(folder);
        }

        RecalculateSelectedCount();
        OnPropertyChanged(nameof(ShowEmptyState));
        UpdateCommandStates();
    }

    private void DetachFolderHandlers()
    {
        foreach (var folder in Folders)
        {
            folder.SelectionChanged -= OnFolderSelectionChanged;
        }
    }

    private void OnFolderSelectionChanged(object? sender, EventArgs e)
    {
        RecalculateSelectedCount();
    }

    private void RecalculateSelectedCount()
    {
        int count = 0;
        foreach (var folder in Folders)
        {
            count += folder.GetSelectedPaths().Count();
        }

        SelectedTracksCount = count;
    }

    private void SetAllChecked(bool isChecked)
    {
        foreach (var folder in Folders)
        {
            folder.SetCheckedRecursive(isChecked);
        }

        RecalculateSelectedCount();
    }

    private void SetAllExpanded(bool isExpanded)
    {
        foreach (var folder in Folders)
        {
            folder.IsExpanded = isExpanded;
        }
    }

    private void UpdateCommandStates()
    {
        LoadCommand.RaiseCanExecuteChanged();
        PlayCommand.RaiseCanExecuteChanged();
        SelectAllCommand.RaiseCanExecuteChanged();
        UnselectAllCommand.RaiseCanExecuteChanged();
        ExpandAllCommand.RaiseCanExecuteChanged();
        CollapseAllCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(CanPlay));
    }

    private static string BuildSourceInfo(AimpLibrarySnapshot snapshot)
    {
        var parts = new List<string>();
        if (snapshot.FromMusicLibraryUi > 0)
        {
            parts.Add($"Фонотека UI: {snapshot.FromMusicLibraryUi}");
        }

        if (snapshot.FromLocalAdb > 0)
        {
            parts.Add($"Local.adb: +{snapshot.FromLocalAdb}");
        }

        if (snapshot.FromLoadedPlaylists > 0)
        {
            parts.Add($"Плейлисты: +{snapshot.FromLoadedPlaylists}");
        }

        return parts.Count > 0
            ? $"Всего: {snapshot.FilePaths.Count} ({string.Join(", ", parts)})"
            : "Файлы в библиотеке не найдены";
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
