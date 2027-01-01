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
public sealed class AimpLibrarySnapshot(
    IReadOnlyList<string> filePaths,
    int fromMusicLibraryUi,
    int fromLocalAdb,
    int fromLoadedPlaylists,
    string? localAdbPath,
    WatchedFolders? watchedFolders = null,
    ISet<string>? audioExtensions = null)
{
    public IReadOnlyList<string> FilePaths { get; } = filePaths;

    public int FromMusicLibraryUi { get; } = fromMusicLibraryUi;

    public int FromLocalAdb { get; } = fromLocalAdb;

    public int FromLoadedPlaylists { get; } = fromLoadedPlaylists;

    public string? LocalAdbPath { get; } = localAdbPath;

    /// <summary>Папки, которые отслеживает AIMP: в них могут лежать ещё не просканированные файлы.</summary>
    public WatchedFolders WatchedFolders { get; } = watchedFolders ?? WatchedFolders.None;

    public ISet<string>? AudioExtensions { get; } = audioExtensions;
}

/// <summary>
/// Собирает список зарегистрированных в AIMP музыкальных файлов:
/// 1) из активного окна фонотеки (IAimpServiceMusicLibraryUI.GetFiles);
/// 2) напрямую из локальной базы фонотеки Local.adb (путь через AimpCorePathType.Audiolibrary);
/// 3) опционально из загруженных плейлистов AIMP (IAimpServicePlaylistManager).
/// Вызывать на главном (UI) потоке AIMP.
/// </summary>
public sealed class AimpLibrarySource(IAimpPlayer player)
{
    private readonly IAimpPlayer _player = player ?? throw new ArgumentNullException(nameof(player));

    public AimpLibrarySnapshot CollectRegisteredFiles(bool includeLoadedPlaylists)
    {
        HashSet<string> allPaths = [with(StringComparer.OrdinalIgnoreCase)];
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
            filePaths: [.. allPaths],
            fromMusicLibraryUi: fromMlUi,
            fromLocalAdb: fromLocalAdb,
            fromLoadedPlaylists: fromPlaylists,
            localAdbPath: localAdbPath,
            watchedFolders: ReadWatchedFolders(_player),
            audioExtensions: allowedExtensions);
    }

    internal static WatchedFolders ReadWatchedFolders(IAimpPlayer player)
    {
        try
        {
            var config = player.ServiceConfig;
            if (config != null)
            {
                var watched = WatchedFolders.Read(key =>
                {
                    var value = config.GetValueAsString(key);
                    return value.ResultType == ActionResultType.OK ? value.Result : null;
                });
                if (watched.Folders.Count > 0)
                {
                    return watched;
                }
            }
        }
        catch
        {
            // Пробуем прочитать файл настроек ниже.
        }

        try
        {
            return WatchedFolders.ReadFromIni(Path.Combine(player.Core.GetPath(AimpCorePathType.Profile), "AIMP.ini"));
        }
        catch
        {
            return WatchedFolders.None;
        }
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

        return [with(StringComparer.OrdinalIgnoreCase), .. LocalAdbPathExtractor.DefaultAudioExtensions];
    }
}
