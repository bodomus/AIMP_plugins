using System;
using System.Collections.Generic;
using System.IO;
using AIMP.SDK;
using AIMP.SDK.FileManager;
using AIMP.SDK.MessageDispatcher;
using AIMP.SDK.MusicLibrary;
using AIMP.SDK.Playlist.Objects;

namespace AimpDateLibrary.Services;

/// <summary>
/// Снимок зарегистрированных файлов, полученных из AIMP.
/// </summary>
public sealed class AimpLibrarySnapshot
{
    public AimpLibrarySnapshot(
        IReadOnlyList<string> filePaths,
        int fromMusicLibraryUi,
        int fromLocalAdb,
        int fromLoadedPlaylists,
        string? localAdbPath)
    {
        FilePaths = filePaths;
        FromMusicLibraryUi = fromMusicLibraryUi;
        FromLocalAdb = fromLocalAdb;
        FromLoadedPlaylists = fromLoadedPlaylists;
        LocalAdbPath = localAdbPath;
    }

    public IReadOnlyList<string> FilePaths { get; }

    public int FromMusicLibraryUi { get; }

    public int FromLocalAdb { get; }

    public int FromLoadedPlaylists { get; }

    public string? LocalAdbPath { get; }
}

/// <summary>
/// Собирает список зарегистрированных в AIMP музыкальных файлов:
/// 1) из активного окна фонотеки (IAimpServiceMusicLibraryUI.GetFiles);
/// 2) напрямую из локальной базы фонотеки Local.adb (путь через AimpCorePathType.Audiolibrary);
/// 3) опционально из загруженных плейлистов AIMP (IAimpServicePlaylistManager).
/// Вызывать на главном (UI) потоке AIMP.
/// </summary>
public sealed class AimpLibrarySource
{
    private readonly IAimpPlayer _player;

    public AimpLibrarySource(IAimpPlayer player)
    {
        _player = player ?? throw new ArgumentNullException(nameof(player));
    }

    public AimpLibrarySnapshot CollectRegisteredFiles(bool includeLoadedPlaylists)
    {
        var allPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var allowedExtensions = GetSupportedAudioExtensions(_player);
        int fromMlUi = 0;
        int fromLocalAdb = 0;
        int fromPlaylists = 0;

        // 1. Официальный API фонотеки AIMP (IAimpServiceMusicLibraryUI)
        try
        {
            var mlUi = _player.ServiceMusicLibraryUi;
            if (mlUi != null)
            {
                var filesResult = mlUi.GetFiles(FilesType.All);
                if (filesResult.ResultType == ActionResultType.OK && filesResult.Result != null)
                {
                    using var fileList = filesResult.Result;
                    int count = fileList.GetCount();
                    for (int i = 0; i < count; i++)
                    {
                        var fileNameRes = fileList.GetFileName(i);
                        if (fileNameRes.ResultType == ActionResultType.OK
                            && !string.IsNullOrWhiteSpace(fileNameRes.Result)
                            && LocalAdbPathExtractor.IsSupportedAudioFile(fileNameRes.Result, allowedExtensions))
                        {
                            if (allPaths.Add(fileNameRes.Result))
                            {
                                fromMlUi++;
                            }
                        }
                    }
                }
            }
        }
        catch
        {
            // Фонотека может быть ещё не открыта в текущей сессии AIMP — продолжаем через Local.adb.
        }

        // 2. Полная база локальной фонотеки Local.adb (работает даже при закрытом окне фонотеки или активном фильтре)
        string? localAdbPath = ResolveLocalAdbPath();
        if (!string.IsNullOrEmpty(localAdbPath) && File.Exists(localAdbPath))
        {
            try
            {
                var adbPaths = LocalAdbPathExtractor.ExtractFromFile(localAdbPath!, allowedExtensions);
                foreach (var path in adbPaths)
                {
                    if (allPaths.Add(path))
                    {
                        fromLocalAdb++;
                    }
                }
            }
            catch
            {
                // Не прерываем работу, если файл временно недоступен.
            }
        }

        // 3. Опционально (или если фонотека пуста) — файлы из загруженных плейлистов
        if (includeLoadedPlaylists)
        {
            try
            {
                var pm = _player.ServicePlaylistManager;
                if (pm != null)
                {
                    int playlistCount = pm.GetLoadedPlaylistCount();
                    for (int p = 0; p < playlistCount; p++)
                    {
                        var plRes = pm.GetLoadedPlaylist(p);
                        if (plRes.ResultType != ActionResultType.OK || plRes.Result == null)
                        {
                            continue;
                        }

                        var filesRes = plRes.Result.GetFiles(PlaylistGetFilesFlag.All);
                        if (filesRes.ResultType == ActionResultType.OK && filesRes.Result != null)
                        {
                            foreach (var file in filesRes.Result)
                            {
                                if (!string.IsNullOrWhiteSpace(file)
                                    && LocalAdbPathExtractor.IsSupportedAudioFile(file, allowedExtensions)
                                    && allPaths.Add(file))
                                {
                                    fromPlaylists++;
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
                // Игнорируем сбои чтения отдельных плейлистов.
            }
        }

        return new AimpLibrarySnapshot(
            filePaths: new List<string>(allPaths),
            fromMusicLibraryUi: fromMlUi,
            fromLocalAdb: fromLocalAdb,
            fromLoadedPlaylists: fromPlaylists,
            localAdbPath: localAdbPath);
    }

    private string? ResolveLocalAdbPath()
    {
        try
        {
            string audioLibDir = _player.Core.GetPath(AimpCorePathType.Audiolibrary);
            if (!string.IsNullOrWhiteSpace(audioLibDir))
            {
                string candidate = Path.Combine(audioLibDir, "Local.adb");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }
        catch
        {
            // Пробуем стандартный путь профиля ниже.
        }

        try
        {
            string profileDir = _player.Core.GetPath(AimpCorePathType.Profile);
            if (!string.IsNullOrWhiteSpace(profileDir))
            {
                string candidate = Path.Combine(profileDir, "AudioLibrary", "Local.adb");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }
        catch
        {
            // Пропускаем.
        }

        string appDataFallback = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "AIMP",
            "AudioLibrary",
            "Local.adb");

        return File.Exists(appDataFallback) ? appDataFallback : null;
    }

    internal static HashSet<string> GetSupportedAudioExtensions(IAimpPlayer player)
    {
        try
        {
            var fileFormats = player.ServiceFileFormats;
            if (fileFormats != null)
            {
                var formatsRes = fileFormats.GetFormats(FileFormats.Audio);
                if (formatsRes.ResultType == ActionResultType.OK && !string.IsNullOrWhiteSpace(formatsRes.Result))
                {
                    return LocalAdbPathExtractor.ParseExtensionsFilter(formatsRes.Result);
                }
            }
        }
        catch
        {
            // Используем встроенный список расширений.
        }

        return new HashSet<string>(LocalAdbPathExtractor.DefaultAudioExtensions, StringComparer.OrdinalIgnoreCase);
    }
}
