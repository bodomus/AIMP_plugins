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
public sealed class DateFilterResult
{
    public DateFilterResult(
        IReadOnlyList<LibraryTreeNode> rootFolders,
        int totalRegisteredFiles,
        int matchedFoldersCount,
        int directMatchedFoldersCount,
        int matchedFilesCount)
    {
        RootFolders = rootFolders;
        TotalRegisteredFiles = totalRegisteredFiles;
        MatchedFoldersCount = matchedFoldersCount;
        DirectMatchedFoldersCount = directMatchedFoldersCount;
        MatchedFilesCount = matchedFilesCount;
    }

    public IReadOnlyList<LibraryTreeNode> RootFolders { get; }

    public int TotalRegisteredFiles { get; }

    public int MatchedFoldersCount { get; }

    public int DirectMatchedFoldersCount { get; }

    public int MatchedFilesCount { get; }
}

/// <summary>
/// Фильтрует зарегистрированные в AIMP файлы и их папки по дате на диске
/// и строит дерево «Папка -> Файлы» с чекбоксами.
/// </summary>
public sealed class DateLibraryFilterService
{
    private readonly IFileSystemMetadataProvider _fileSystem;

    public DateLibraryFilterService(IFileSystemMetadataProvider fileSystem)
    {
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
    }

    public DateFilterResult FilterByDate(
        IEnumerable<string> registeredFilePaths,
        DateTime targetDate,
        DateFilterMode mode,
        CancellationToken cancellationToken = default)
    {
        if (registeredFilePaths == null)
        {
            throw new ArgumentNullException(nameof(registeredFilePaths));
        }

        DateTime targetDay = targetDate.Date;

        // Дедупликация и группировка всех зарегистрированных файлов по родительской папке.
        var uniqueFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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

            string? directory = TryGetDirectoryName(normalized);
            if (string.IsNullOrWhiteSpace(directory))
            {
                continue;
            }

            if (!filesByDirectory.TryGetValue(directory!, out var dirFiles))
            {
                dirFiles = new List<string>();
                filesByDirectory[directory!] = dirFiles;
            }

            dirFiles.Add(normalized);
        }

        var rootFolders = new List<LibraryTreeNode>();
        int directMatchedFoldersCount = 0;
        int totalMatchedFilesCount = 0;

        foreach (var pair in filesByDirectory.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();

            string folderPath = pair.Key;
            List<string> dirFiles = pair.Value;

            DateTime? folderDate = _fileSystem.GetDirectoryDate(folderPath, mode);
            bool folderMatchedByDate = folderDate.HasValue && folderDate.Value.Date == targetDay;

            var matchedChildren = new List<(string Path, string Name, DateTime? DiskDate, bool FileMatched)>();
            int directlyMatchedFilesInFolder = 0;

            foreach (var filePath in dirFiles.OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase))
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!_fileSystem.FileExists(filePath))
                {
                    continue;
                }

                DateTime? fileDate = _fileSystem.GetFileDate(filePath, mode);
                bool fileMatchedByDate = fileDate.HasValue && fileDate.Value.Date == targetDay;

                if (fileMatchedByDate)
                {
                    directlyMatchedFilesInFolder++;
                }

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

            if (!folderMatchedByDate && matchedChildren.Count == 0)
            {
                continue;
            }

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
            totalRegisteredFiles: uniqueFiles.Count,
            matchedFoldersCount: rootFolders.Count,
            directMatchedFoldersCount: directMatchedFoldersCount,
            matchedFilesCount: totalMatchedFilesCount);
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
