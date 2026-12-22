using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Threading;
using AIMP.SDK;
using AIMP.SDK.Playlist.Objects;

namespace AimpDateLibrary.Services;

/// <summary>
/// Результат создания плейлиста и запуска воспроизведения в AIMP.
/// </summary>
public sealed class PlaylistLaunchResult
{
    public PlaylistLaunchResult(bool success, string playlistName, int addedCount, string? errorMessage = null)
    {
        Success = success;
        PlaylistName = playlistName;
        AddedCount = addedCount;
        ErrorMessage = errorMessage;
    }

    public bool Success { get; }

    public string PlaylistName { get; }

    public int AddedCount { get; }

    public string? ErrorMessage { get; }
}

/// <summary>
/// Интерфейс запуска воспроизведения выбранных элементов в новом плейлисте AIMP.
/// </summary>
public interface IPlaylistLauncher
{
    PlaylistLaunchResult CreatePlaylistAndPlay(string playlistName, IReadOnlyList<string> paths);
}

/// <summary>
/// Реализация создания нового плейлиста, добавления выбранных аудиофайлов и запуска воспроизведения в AIMP.
/// Вызывать на главном (UI) потоке AIMP.
/// </summary>
public sealed class AimpPlaylistLauncher : IPlaylistLauncher
{
    private const int AsyncPollIntervalMs = 50;
    private const int AsyncPollMaxAttempts = 100; // 5 секунд

    private readonly IAimpPlayer _player;
    private DispatcherTimer? _pendingPlayTimer;

    public AimpPlaylistLauncher(IAimpPlayer player)
    {
        _player = player ?? throw new ArgumentNullException(nameof(player));
    }

    public PlaylistLaunchResult CreatePlaylistAndPlay(string playlistName, IReadOnlyList<string> paths)
    {
        if (paths == null || paths.Count == 0)
        {
            return new PlaylistLaunchResult(false, playlistName, 0, "Не выбрано ни одного файла или папки.");
        }

        var allowedExtensions = AimpLibrarySource.GetSupportedAudioExtensions(_player);
        var validAudioPaths = FilterValidAudioFiles(paths, allowedExtensions);
        if (validAudioPaths.Count == 0)
        {
            return new PlaylistLaunchResult(
                false,
                playlistName,
                0,
                "Среди выбранных элементов нет существующих аудиофайлов поддерживаемых форматов.");
        }

        var playlistManager = _player.ServicePlaylistManager;
        if (playlistManager == null)
        {
            return new PlaylistLaunchResult(false, playlistName, 0, "Сервис управления плейлистами AIMP недоступен.");
        }

        StopPendingPlayTimer();

        var createResult = playlistManager.CreatePlaylist(playlistName, isActive: true);
        if (createResult.ResultType != ActionResultType.OK || createResult.Result == null)
        {
            return new PlaylistLaunchResult(
                false,
                playlistName,
                0,
                $"Не удалось создать плейлист в AIMP (код: {createResult.ResultType}).");
        }

        var playlist = createResult.Result;
        string currentStep = "подготовка";
        try
        {
            currentStep = "добавление треков";
            var addOutcome = TryAddTracks(playlist, validAudioPaths, out string? addError);
            if (!addOutcome)
            {
                TryCloseEmptyPlaylist(playlist);
                return new PlaylistLaunchResult(
                    false,
                    playlistName,
                    0,
                    addError ?? "Не удалось добавить файлы в плейлист.");
            }

            currentStep = "активация плейлиста";
            try
            {
                playlistManager.SetActivePlaylist(playlist);
            }
            catch
            {
                // CreatePlaylist(..., isActive: true) уже делает плейлист активным.
            }

            currentStep = "запуск воспроизведения";
            int actualCount = playlist.GetItemCount();
            if (actualCount > 0)
            {
                TryStartPlayback(playlist);
                return new PlaylistLaunchResult(
                    success: true,
                    playlistName: playlistName,
                    addedCount: actualCount);
            }

            // При асинхронном добавлении (PlaylistFlags = 0) элементы появляются в плейлисте через несколько мс.
            SchedulePlaybackWhenItemsReady(playlist);
            return new PlaylistLaunchResult(
                success: true,
                playlistName: playlistName,
                addedCount: validAudioPaths.Count);
        }
        catch (Exception ex)
        {
            TryCloseEmptyPlaylist(playlist);
            return new PlaylistLaunchResult(
                false,
                playlistName,
                0,
                $"Ошибка при создании плейлиста ({currentStep}): {ex.Message}");
        }
    }

    private List<string> FilterValidAudioFiles(IReadOnlyList<string> paths, ISet<string> allowedExtensions)
    {
        var result = new List<string>(paths.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawPath in paths)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
            {
                continue;
            }

            string candidate = rawPath.Trim();
            if (!seen.Add(candidate))
            {
                continue;
            }

            // Пропускаем директории, отсутствующие файлы и неаудио-файлы.
            if (Directory.Exists(candidate) || !File.Exists(candidate))
            {
                continue;
            }

            if (!LocalAdbPathExtractor.IsSupportedAudioFile(candidate, allowedExtensions))
            {
                continue;
            }

            result.Add(candidate);
        }

        return result;
    }

    private static bool TryAddTracks(IAimpPlaylist playlist, IReadOnlyList<string> audioPaths, out string? errorMessage)
    {
        errorMessage = null;
        const PlaylistFlags asyncFlags = 0;

        // 1. Основной путь: пакетное асинхронное добавление (рекомендуемый режим AIMP SDK без NoAsync).
        try
        {
            playlist.BeginUpdate();
            try
            {
                var addResult = playlist.AddList(
                    audioPaths.ToList(),
                    asyncFlags,
                    PlaylistFilePosition.EndPosition);

                if (addResult.ResultType == ActionResultType.OK)
                {
                    return true;
                }

                errorMessage = $"AddList вернул код {addResult.ResultType}.";
            }
            finally
            {
                playlist.EndUpdate();
            }
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
        }

        // 2. Резервный путь: поштучное добавление через IAimpPlaylist.Add (не использует IAIMPObjectList).
        int succeeded = 0;
        string? lastItemError = null;

        bool updateStarted = false;
        try
        {
            playlist.BeginUpdate();
            updateStarted = true;
        }
        catch
        {
            updateStarted = false;
        }

        try
        {
            foreach (var path in audioPaths)
            {
                try
                {
                    var singleRes = playlist.Add(path, asyncFlags, PlaylistFilePosition.EndPosition);
                    if (singleRes.ResultType == ActionResultType.OK)
                    {
                        succeeded++;
                    }
                    else
                    {
                        lastItemError = $"код {singleRes.ResultType}";
                    }
                }
                catch (Exception ex)
                {
                    lastItemError = ex.Message;
                }
            }
        }
        finally
        {
            if (updateStarted)
            {
                try
                {
                    playlist.EndUpdate();
                }
                catch
                {
                    // Игнорируем сбой завершения обновления.
                }
            }
        }

        if (succeeded > 0)
        {
            errorMessage = null;
            return true;
        }

        if (!string.IsNullOrEmpty(lastItemError))
        {
            errorMessage = $"Не удалось добавить аудиофайлы в плейлист: {lastItemError}";
        }
        else if (!string.IsNullOrEmpty(errorMessage))
        {
            errorMessage = $"Не удалось добавить аудиофайлы в плейлист: {errorMessage}";
        }

        return false;
    }

    private void SchedulePlaybackWhenItemsReady(IAimpPlaylist playlist)
    {
        int attempts = 0;
        var timer = new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = TimeSpan.FromMilliseconds(AsyncPollIntervalMs)
        };

        timer.Tick += (_, _) =>
        {
            attempts++;
            try
            {
                if (playlist.GetItemCount() > 0)
                {
                    StopPendingPlayTimer();
                    TryStartPlayback(playlist);
                    return;
                }
            }
            catch
            {
                StopPendingPlayTimer();
                return;
            }

            if (attempts >= AsyncPollMaxAttempts)
            {
                StopPendingPlayTimer();
            }
        };

        _pendingPlayTimer = timer;
        timer.Start();
    }

    private void StopPendingPlayTimer()
    {
        if (_pendingPlayTimer != null)
        {
            _pendingPlayTimer.Stop();
            _pendingPlayTimer = null;
        }
    }

    private void TryStartPlayback(IAimpPlaylist playlist)
    {
        var playerService = _player.ServicePlayer;
        if (playerService == null)
        {
            return;
        }

        try
        {
            var firstItemRes = playlist.GetItem(0);
            if (firstItemRes.ResultType == ActionResultType.OK && firstItemRes.Result != null)
            {
                var playItemRes = playerService.Play(firstItemRes.Result);
                if (playItemRes.ResultType == ActionResultType.OK)
                {
                    return;
                }
            }
        }
        catch
        {
            // Пробуем воспроизведение всего плейлиста ниже.
        }

        try
        {
            playerService.Play(playlist);
        }
        catch
        {
            // Не прерываем работу, если воспроизведение не удалось запустить программно.
        }
    }

    private static void TryCloseEmptyPlaylist(IAimpPlaylist playlist)
    {
        try
        {
            if (playlist.GetItemCount() == 0)
            {
                playlist.Close(PlaylistCloseFlag.ForceRemove);
            }
        }
        catch
        {
            // Игнорируем ошибку при удалении пустого плейлиста.
        }
    }
}
