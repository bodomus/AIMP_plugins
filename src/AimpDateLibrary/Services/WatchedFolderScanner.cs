using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using AimpDateLibrary.Models;

namespace AimpDateLibrary.Services;

/// <summary>
/// Даты файла, полученные при обходе папки.
/// </summary>
public readonly struct DiskFileDates(DateTime lastWrite, DateTime creation)
{
    public DateTime Get(DateFilterMode mode) => mode == DateFilterMode.CreationTime ? creation : lastWrite;
}

/// <summary>
/// Аудиофайлы, найденные на диске в отслеживаемых папках.
/// </summary>
public sealed class WatchedFolderScanResult(
    IReadOnlyDictionary<string, DiskFileDates> files,
    IReadOnlyList<string> unavailableFolders)
{
    public static readonly WatchedFolderScanResult Empty = new(new Dictionary<string, DiskFileDates>(), []);

    public IReadOnlyDictionary<string, DiskFileDates> Files { get; } = files;

    public IReadOnlyList<string> UnavailableFolders { get; } = unavailableFolders;
}

/// <summary>
/// Ищет аудиофайлы в отслеживаемых папках AIMP прямо на диске, включая те, которые AIMP ещё не просканировал.
/// Вызывать в фоновом потоке.
/// </summary>
public static class WatchedFolderScanner
{
    public static WatchedFolderScanResult Scan(
        WatchedFolders watched,
        ISet<string>? extensions,
        CancellationToken cancellationToken = default)
    {
        var files = new Dictionary<string, DiskFileDates>(StringComparer.OrdinalIgnoreCase);
        List<string> unavailable = [];
        HashSet<string> excluded = [with(StringComparer.OrdinalIgnoreCase)];
        foreach (var path in watched.Excluded)
        {
            excluded.Add(path.TrimEnd('\\'));
        }

        foreach (var folder in watched.Folders)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!Directory.Exists(folder.Path))
            {
                unavailable.Add(folder.Path);
                continue;
            }

            var pending = new Stack<DirectoryInfo>();
            pending.Push(new DirectoryInfo(folder.Path));
            while (pending.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var directory = pending.Pop();

                try
                {
                    if (excluded.Contains(directory.FullName.TrimEnd('\\')))
                    {
                        continue;
                    }

                    // Даты приходят вместе со списком файлов, отдельных обращений к диску не нужно.
                    foreach (var entry in directory.EnumerateFileSystemInfos())
                    {
                        if (entry is DirectoryInfo subfolder)
                        {
                            if (folder.IncludeSubfolders && !IsSkipped(subfolder.Attributes))
                            {
                                pending.Push(subfolder);
                            }
                        }
                        else if (LocalAdbPathExtractor.IsSupportedAudioFile(entry.Name, extensions))
                        {
                            files[entry.FullName] = new DiskFileDates(entry.LastWriteTime, entry.CreationTime);
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    // Недоступная папка или слишком длинный путь не должны прерывать поиск в остальных.
                }
            }
        }

        return new WatchedFolderScanResult(files, unavailable);
    }

    /// <summary>Пропускает корзину и служебные папки, а также ссылки на папки: они могут замкнуть обход в кольцо.</summary>
    private static bool IsSkipped(FileAttributes attributes) =>
        (attributes & FileAttributes.ReparsePoint) != 0
        || (attributes & (FileAttributes.Hidden | FileAttributes.System)) == (FileAttributes.Hidden | FileAttributes.System);
}