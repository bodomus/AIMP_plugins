using System;
using System.Collections.Generic;
using System.Linq;
using AIMP.SDK;
using AIMP.SDK.Playlist.Objects;

namespace AimpDateLibrary.Services;

/// <summary>
/// Результат создания плейлиста и запуска воспроизведения в AIMP.
/// </summary>
public sealed class PlaylistLaunchResult(bool success, string playlistName, int addedCount, string? errorMessage = null)
{
    public bool Success { get; } = success;

    public string PlaylistName { get; } = playlistName;

    public int AddedCount { get; } = addedCount;

    public string? ErrorMessage { get; } = errorMessage;
}

/// <summary>
/// Интерфейс запуска воспроизведения выбранных элементов в новом плейлисте AIMP.
/// </summary>
public interface IPlaylistLauncher
{
    PlaylistLaunchResult CreatePlaylistAndPlay(string playlistName, IReadOnlyList<string> paths);
}

/// <summary>
/// Реализация создания нового плейлиста, добавления выбранных файлов/папок и запуска воспроизведения в AIMP.
/// Вызывать на главном (UI) потоке AIMP.
/// </summary>
public sealed class AimpPlaylistLauncher(IAimpPlayer player) : IPlaylistLauncher
{
    private readonly IAimpPlayer _player = player ?? throw new ArgumentNullException(nameof(player));

    public PlaylistLaunchResult CreatePlaylistAndPlay(string playlistName, IReadOnlyList<string> paths)
    {
        if (paths == null || paths.Count == 0)
        {
            return new PlaylistLaunchResult(false, playlistName, 0, "Не выбрано ни одного файла или папки.");
        }

        var uniquePaths = paths
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (uniquePaths.Count == 0)
        {
            return new PlaylistLaunchResult(false, playlistName, 0, "Список выбранных путей пуст.");
        }

        var playlistManager = _player.ServicePlaylistManager;
        if (playlistManager == null)
        {
            return new PlaylistLaunchResult(false, playlistName, 0, "Сервис управления плейлистами AIMP недоступен.");
        }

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
        try
        {
            playlist.BeginUpdate();
            try
            {
                // PlaylistFlags.NoAsync гарантирует синхронное добавление перед запуском воспроизведения.
                var addResult = playlist.AddList(
                    uniquePaths,
                    PlaylistFlags.NoAsync,
                    PlaylistFilePosition.EndPosition);

                if (addResult.ResultType != ActionResultType.OK)
                {
                    return new PlaylistLaunchResult(
                        false,
                        playlistName,
                        0,
                        $"Не удалось добавить файлы в плейлист (код: {addResult.ResultType}).");
                }
            }
            finally
            {
                playlist.EndUpdate();
            }

            playlistManager.SetActivePlaylist(playlist);

            int actualCount = playlist.GetItemCount();
            if (actualCount <= 0)
            {
                return new PlaylistLaunchResult(
                    false,
                    playlistName,
                    0,
                    $"AIMP не добавил ни одного файла в плейлист «{playlistName}».");
            }

            var playerService = _player.ServicePlayer;
            if (playerService == null)
            {
                return new PlaylistLaunchResult(
                    false,
                    playlistName,
                    actualCount,
                    $"Плейлист «{playlistName}» создан ({actualCount} треков), но сервис воспроизведения AIMP недоступен.");
            }

            var firstItemRes = playlist.GetItem(0);
            var playResult = firstItemRes.ResultType == ActionResultType.OK && firstItemRes.Result != null
                ? playerService.Play(firstItemRes.Result)
                : playerService.Play(playlist);

            if (playResult.ResultType != ActionResultType.OK)
            {
                return new PlaylistLaunchResult(
                    false,
                    playlistName,
                    actualCount,
                    $"Плейлист «{playlistName}» создан ({actualCount} треков), но воспроизведение не запустилось (код: {playResult.ResultType}).");
            }

            return new PlaylistLaunchResult(
                success: true,
                playlistName: playlistName,
                addedCount: actualCount);
        }
        catch (Exception ex)
        {
            return new PlaylistLaunchResult(
                false,
                playlistName,
                0,
                $"Ошибка при создании плейлиста: {ex.Message}");
        }
    }
}
