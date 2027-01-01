using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using AimpDateLibrary.Models;

namespace AimpDateLibrary.Services;

/// <summary>
/// Результат фильтрации зарегистрированных файлов и папок по дате на диске.
/// </summary>
public sealed class DateFilterResult(
    IReadOnlyList<LibraryTreeNode> rootFolders,
    int totalFiles,
    int newFilesCount,
    int matchedFoldersCount,
    int directMatchedFoldersCount,
    int matchedFilesCount)
{
    public IReadOnlyList<LibraryTreeNode> RootFolders { get; } = rootFolders;

    public int TotalFiles { get; } = totalFiles;

    /// <summary>Сколько файлов найдено на диске, но ещё не добавлено в фонотеку AIMP.</summary>
    public int NewFilesCount { get; } = newFilesCount;

    public int MatchedFoldersCount { get; } = matchedFoldersCount;

    public int DirectMatchedFoldersCount { get; } = directMatchedFoldersCount;

    public int MatchedFilesCount { get; } = matchedFilesCount;
}

/// <summary>
/// Фильтрует файлы фонотеки AIMP и отслеживаемых ею папок по дате на диске
/// и строит дерево «Папка -> Файлы» с чекбоксами.
/// </summary>
public sealed class DateLibraryFilterService(
    IFileSystemMetadataProvider fileSystem,
    Func<string, string?>? readCueText = null)
{
    private readonly Func<string, string?> _readCueText = readCueText ?? CueSheet.ReadText;

    private readonly IFileSystemMetadataProvider _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));

    public DateFilterResult FilterByDate(
        IEnumerable<string> registeredFilePaths,
        DateTime targetDate,
        DateFilterMode mode,
        CancellationToken cancellationToken = default,
        IReadOnlyDictionary<string, DiskFileDates>? filesOnDisk = null)
    {
        if (registeredFilePaths == null)
        {
            throw new ArgumentNullException(nameof(registeredFilePaths));
        }

        DateTime targetDay = targetDate.Date;

        // Дедупликация и группировка всех зарегистрированных файлов по родительской папке.
        HashSet<string> uniqueFiles = [with(StringComparer.OrdinalIgnoreCase)];
        var filesByDirectory = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawPath in registeredFilePaths)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(rawPath))
            {
                continue;
            }

            string normalized = NormalizeFilePath(rawPath);
            if (string.IsNullOrEmpty(normalized) || !uniqueFiles.Add(normalized))
            {
                continue;
            }

            AddToDirectory(filesByDirectory, normalized);
        }

        // Файлы из отслеживаемых папок, которых ещё нет в фонотеке.
        HashSet<string> newFiles = [with(StringComparer.OrdinalIgnoreCase)];
        foreach (var path in filesOnDisk?.Keys ?? [])
        {
            if (uniqueFiles.Add(path))
            {
                newFiles.Add(path);
                AddToDirectory(filesByDirectory, path);
            }
        }

        List<LibraryTreeNode> rootFolders = [];
        int directMatchedFoldersCount = 0;
        int totalMatchedFilesCount = 0;

        foreach (var pair in filesByDirectory.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();

            string folderPath = pair.Key;
            List<string> dirFiles = pair.Value;

            DateTime? folderDate = _fileSystem.GetDirectoryDate(folderPath, mode);
            bool folderMatchedByDate = folderDate.HasValue && folderDate.Value.Date == targetDay;

            List<(string Path, string Name, DateTime? DiskDate, bool FileMatched)> matchedChildren = [];

            foreach (var filePath in dirFiles.OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase))
            {
                cancellationToken.ThrowIfCancellationRequested();

                DateTime? fileDate;
                if (filesOnDisk != null && filesOnDisk.TryGetValue(filePath, out var knownDates))
                {
                    fileDate = knownDates.Get(mode);
                }
                else if (_fileSystem.FileExists(filePath))
                {
                    fileDate = _fileSystem.GetFileDate(filePath, mode);
                }
                else
                {
                    continue;
                }

                bool fileMatchedByDate = fileDate.HasValue && fileDate.Value.Date == targetDay;

                // Включаем файл, если совпала дата самого файла ИЛИ дата всей папки на диске.
                if (fileMatchedByDate || folderMatchedByDate)
                {
                    matchedChildren.Add((
                        filePath,
                        Path.GetFileName(filePath),
                        fileDate,
                        fileMatchedByDate));
                }
            }

            if (matchedChildren.Any(c => newFiles.Contains(c.Path)))
            {
                matchedChildren = MergeCueImages(matchedChildren, dirFiles, newFiles);
            }

            if (matchedChildren.Count == 0)
            {
                continue;
            }

            int directlyMatchedFilesInFolder = matchedChildren.Count(c => c.FileMatched);

            if (folderMatchedByDate)
            {
                directMatchedFoldersCount++;
            }

            string folderBadge = (folderMatchedByDate, directlyMatchedFilesInFolder > 0) switch
            {
                (true, true) => "папка и файлы за дату",
                (true, false) => "папка сохранена за дату",
                _ => string.Empty
            };

            var folderNode = new LibraryTreeNode(
                name: folderPath,
                fullPath: folderPath,
                isFolder: true,
                diskDate: folderDate,
                matchedDirectly: folderMatchedByDate,
                badgeText: folderBadge);

            foreach (var item in matchedChildren)
            {
                string fileBadge = item.FileMatched
                    ? "за дату"
                    : "из папки за дату";
                if (newFiles.Contains(item.Path))
                {
                    fileBadge += ", ещё нет в фонотеке";
                }

                var fileNode = new LibraryTreeNode(
                    name: item.Name,
                    fullPath: item.Path,
                    isFolder: false,
                    diskDate: item.DiskDate,
                    matchedDirectly: item.FileMatched,
                    badgeText: fileBadge,
                    parent: folderNode);

                folderNode.AddChild(fileNode);
                totalMatchedFilesCount++;
            }

            rootFolders.Add(folderNode);
        }

        return new DateFilterResult(
            rootFolders: rootFolders,
            totalFiles: uniqueFiles.Count,
            newFilesCount: newFiles.Count,
            matchedFoldersCount: rootFolders.Count,
            directMatchedFoldersCount: directMatchedFoldersCount,
            matchedFilesCount: totalMatchedFilesCount);
    }

    /// <summary>
    /// Образ альбома с CUE показывает одной строкой (через CUE, чтобы AIMP разбил его на треки),
    /// а новые CUE, которые описывают отдельные файлы, убирает: эти файлы уже есть в списке.
    /// </summary>
    private List<(string Path, string Name, DateTime? DiskDate, bool FileMatched)> MergeCueImages(
        List<(string Path, string Name, DateTime? DiskDate, bool FileMatched)> matched,
        List<string> dirFiles,
        HashSet<string> newFiles)
    {
        var cues = dirFiles.Where(IsCue).OrderBy(newFiles.Contains).ThenBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();
        if (cues.Count == 0)
        {
            return matched;
        }

        List<string> audioFiles = [.. dirFiles.Where(f => !IsCue(f))];
        HashSet<string> usedImages = [with(StringComparer.OrdinalIgnoreCase)];
        foreach (var cue in cues)
        {
            bool isNewCue = newFiles.Contains(cue);
            string? image = CueSheet.FindImage(cue, _readCueText(cue), audioFiles);
            bool cueIsUsable = image != null && (!isNewCue || newFiles.Contains(image)) && usedImages.Add(image);
            if (!cueIsUsable)
            {
                if (isNewCue)
                {
                    matched.RemoveAll(c => IsSame(c.Path, cue));
                }

                continue;
            }

            int imageIndex = matched.FindIndex(c => IsSame(c.Path, image!));
            if (imageIndex < 0 || !newFiles.Contains(image!))
            {
                continue;
            }

            var imageItem = matched[imageIndex];
            matched.RemoveAt(imageIndex);
            matched.RemoveAll(c => IsSame(c.Path, cue));
            matched.Add((cue, Path.GetFileName(cue), imageItem.DiskDate, imageItem.FileMatched));
        }

        return [.. matched.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)];
    }

    private static bool IsCue(string path) => path.EndsWith(".cue", StringComparison.OrdinalIgnoreCase);

    private static bool IsSame(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static void AddToDirectory(Dictionary<string, List<string>> filesByDirectory, string path)
    {
        string? directory = TryGetDirectoryName(path);
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        if (!filesByDirectory.TryGetValue(directory!, out var dirFiles))
        {
            dirFiles = [];
            filesByDirectory[directory!] = dirFiles;
        }

        dirFiles.Add(path);
    }

    private static string NormalizeFilePath(string rawPath)
    {
        string trimmed = rawPath.Trim();

        // Убираем file:/// URI-префикс, если вдруг встретился.
        if (trimmed.StartsWith("file:///", StringComparison.OrdinalIgnoreCase))
        {
            if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) && uri.IsFile)
            {
                trimmed = uri.LocalPath;
            }
        }

        // Пропускаем сетевые потоки (http/https/rtsp и т.д.).
        if (trimmed.Contains("://"))
        {
            return string.Empty;
        }

        // Убираем суффикс субтрека CUE (например, "C:\Music\album.cue:01"), сохраняя сам путь к файлу.
        int secondColon = trimmed.IndexOf(':', Math.Min(2, trimmed.Length));
        if (secondColon > 1)
        {
            trimmed = trimmed.Substring(0, secondColon);
        }

        return trimmed;
    }

    private static string? TryGetDirectoryName(string path)
    {
        try
        {
            return Path.GetDirectoryName(path);
        }
        catch
        {
            return null;
        }
    }
}
