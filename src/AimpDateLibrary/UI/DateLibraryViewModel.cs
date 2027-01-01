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
public sealed class DateModeOption(DateFilterMode mode, string title)
{
    public DateFilterMode Mode { get; } = mode;

    public string Title { get; } = title;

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

    private bool _hasLoadedOnce;
    private bool _isBulkSelection;
    private CancellationTokenSource? _loadCts;

    public DateLibraryViewModel(
        Func<bool, AimpLibrarySnapshot> libraryCollector,
        DateLibraryFilterService filterService,
        IPlaylistLauncher playlistLauncher)
    {
        _libraryCollector = libraryCollector ?? throw new ArgumentNullException(nameof(libraryCollector));
        _filterService = filterService ?? throw new ArgumentNullException(nameof(filterService));
        _playlistLauncher = playlistLauncher ?? throw new ArgumentNullException(nameof(playlistLauncher));

        _playlistLauncher.LaunchCompleted += ShowLaunchResult;
        SelectedDateMode = DateModeOptions[0];

        LoadCommand = new RelayCommand(async () => await LoadAsync(), () => !IsLoading && SelectedDate.HasValue);
        PlayCommand = new RelayCommand(PlaySelected, () => CanPlay);
        SelectAllCommand = new RelayCommand(() => SetAllChecked(true), () => !IsLoading && Folders.Count > 0);
        UnselectAllCommand = new RelayCommand(() => SetAllChecked(false), () => !IsLoading && Folders.Count > 0);
        ExpandAllCommand = new RelayCommand(() => SetAllExpanded(true), () => Folders.Count > 0);
        CollapseAllCommand = new RelayCommand(() => SetAllExpanded(false), () => Folders.Count > 0);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<DateModeOption> DateModeOptions { get; } =
    [
        new(DateFilterMode.LastWriteTime, "Дата изменения на диске"),
        new(DateFilterMode.CreationTime, "Дата создания на диске")
    ];

    public ObservableCollection<LibraryTreeNode> Folders { get; } = [];

    public RelayCommand LoadCommand { get; }

    public RelayCommand PlayCommand { get; }

    public RelayCommand SelectAllCommand { get; }

    public RelayCommand UnselectAllCommand { get; }

    public RelayCommand ExpandAllCommand { get; }

    public RelayCommand CollapseAllCommand { get; }

    public DateTime? SelectedDate
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            OnPropertyChanged();
            LoadCommand.RaiseCanExecuteChanged();
        }
    } = DateTime.Today;

    public DateModeOption SelectedDateMode
    {
        get;
        set
        {
            if (field == value || value == null)
            {
                return;
            }

            field = value;
            OnPropertyChanged();
        }
    }

    public bool IncludeLoadedPlaylists
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            OnPropertyChanged();
        }
    }

    public bool IsLoading
    {
        get;
        private set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowEmptyState));
            UpdateCommandStates();
        }
    }

    public bool ShowEmptyState => !IsLoading && Folders.Count == 0;

    public string EmptyStateText => _hasLoadedOnce
        ? "За выбранную дату не найдено файлов или папок."
        : "Укажите дату выше и нажмите «Загрузить», чтобы показать файлы и папки из фонотеки AIMP и отслеживаемых ею папок.";

    public int SelectedTracksCount
    {
        get;
        private set
        {
            if (field == value)
            {
                return;
            }

            field = value;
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
        get;
        private set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            OnPropertyChanged();
        }
    } = "Выберите дату и нажмите «Загрузить».";

    public string SourceInfoText
    {
        get;
        private set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            OnPropertyChanged();
        }
    } = string.Empty;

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
            SourceInfoText = BuildSourceInfo(snapshot, 0);

            if (snapshot.FilePaths.Count == 0 && snapshot.WatchedFolders.Folders.Count == 0)
            {
                ReplaceFolders([]);
                _hasLoadedOnce = true;
                OnPropertyChanged(nameof(EmptyStateText));
                StatusMessage = "В фонотеке AIMP не найдено зарегистрированных файлов. Добавьте музыку в фонотеку или включите учёт открытых плейлистов.";
                return;
            }

            // Обход отслеживаемых папок и проверка дат — в фоновом потоке, чтобы AIMP не зависал.
            var (result, unavailableFolders) = await Task.Run(
                () =>
                {
                    var scan = WatchedFolderScanner.Scan(snapshot.WatchedFolders, snapshot.AudioExtensions, ct);
                    return (_filterService.FilterByDate(snapshot.FilePaths, targetDate, mode, ct, scan.Files), scan.UnavailableFolders);
                },
                ct);

            ct.ThrowIfCancellationRequested();
            SourceInfoText = BuildSourceInfo(snapshot, result.NewFilesCount);

            ReplaceFolders(result.RootFolders);
            _hasLoadedOnce = true;
            OnPropertyChanged(nameof(EmptyStateText));

            if (result.RootFolders.Count == 0)
            {
                StatusMessage = $"За {targetDate:dd.MM.yyyy} совпадений не найдено (проверено {result.TotalFiles} файлов).";
            }
            else
            {
                StatusMessage =
                    $"За {targetDate:dd.MM.yyyy} найдено: {result.MatchedFoldersCount} папок, {result.MatchedFilesCount} файлов " +
                    $"(из {result.TotalFiles} проверенных). Выбрано: {SelectedTracksCount}.";
            }

            if (unavailableFolders.Count > 0)
            {
                StatusMessage += $" Недоступны папки: {string.Join(", ", unavailableFolders)}.";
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

        ShowLaunchResult(_playlistLauncher.CreatePlaylistAndPlay(playlistName, selectedPaths));
    }

    private void ShowLaunchResult(PlaylistLaunchResult result)
    {
        StatusMessage = result switch
        {
            { IsPending: true } => $"Создан плейлист «{result.PlaylistName}», AIMP добавляет файлы ({result.AddedCount})...",
            { Success: true } => $"Создан плейлист «{result.PlaylistName}» ({result.AddedCount} треков), воспроизведение запущено.",
            _ => result.ErrorMessage ?? "Не удалось запустить воспроизведение."
        };
    }

    public IReadOnlyList<string> GetSelectedPaths()
    {
        List<string> result = [];
        HashSet<string> seen = [with(StringComparer.OrdinalIgnoreCase)];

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
        _playlistLauncher.LaunchCompleted -= ShowLaunchResult;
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
        if (!_isBulkSelection)
        {
            RecalculateSelectedCount();
        }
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
        // Пересчитываем количество один раз, а не после каждой папки.
        _isBulkSelection = true;
        try
        {
            foreach (var folder in Folders)
            {
                folder.SetCheckedRecursive(isChecked);
            }
        }
        finally
        {
            _isBulkSelection = false;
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

    private static string BuildSourceInfo(AimpLibrarySnapshot snapshot, int newFilesCount)
    {
        List<string> parts = [];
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

        if (newFilesCount > 0)
        {
            parts.Add($"Ещё не в фонотеке: +{newFilesCount}");
        }

        return parts.Count > 0
            ? $"Всего: {snapshot.FilePaths.Count + newFilesCount} ({string.Join(", ", parts)})"
            : "Файлы в библиотеке не найдены";
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
