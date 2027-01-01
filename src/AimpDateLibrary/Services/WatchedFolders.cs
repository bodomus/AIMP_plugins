using System;
using System.Collections.Generic;
using System.IO;

namespace AimpDateLibrary.Services;

/// <summary>
/// Папка, за которой следит фонотека AIMP (Настройки → Фонотека).
/// </summary>
public sealed class WatchedFolder(string path, bool includeSubfolders)
{
    public string Path { get; } = path;

    public bool IncludeSubfolders { get; } = includeSubfolders;
}

/// <summary>
/// Читает из настроек AIMP список отслеживаемых и исключённых папок локальной фонотеки.
/// </summary>
public sealed class WatchedFolders(IReadOnlyList<WatchedFolder> folders, IReadOnlyList<string> excluded)
{
    private const string Section = "MusicLibrary.TAIMPMLLocalDataStorage.SearchOptions";

    public static readonly WatchedFolders None = new([], []);

    public IReadOnlyList<WatchedFolder> Folders { get; } = folders;

    public IReadOnlyList<string> Excluded { get; } = excluded;

    /// <param name="readValue">Возвращает значение по ключу вида "Секция\Имя" или null, если его нет.</param>
    public static WatchedFolders Read(Func<string, string?> readValue)
    {
        List<WatchedFolder> folders = [];
        foreach (var (key, path) in ReadPaths(readValue, "SearchPath"))
        {
            // AIMP пишет ключ Recursive, только когда флажок «Sub-folders» снят.
            folders.Add(new WatchedFolder(path, readValue(key + ".Recursive")?.Trim() != "0"));
        }

        List<string> excluded = [];
        foreach (var (_, path) in ReadPaths(readValue, "ExcludedPath"))
        {
            excluded.Add(path);
        }

        return new WatchedFolders(folders, excluded);
    }

    /// <summary>
    /// Читает те же настройки из файла AIMP.ini.
    /// </summary>
    public static WatchedFolders ReadFromIni(string iniPath)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string section = string.Empty;

        using var stream = new FileStream(iniPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith("[", StringComparison.Ordinal) && line.EndsWith("]", StringComparison.Ordinal))
            {
                section = line.Substring(1, line.Length - 2);
                continue;
            }

            int separator = line.IndexOf('=');
            if (separator > 0)
            {
                values[section + "\\" + line.Substring(0, separator)] = line.Substring(separator + 1);
            }
        }

        return Read(key => values.TryGetValue(key, out var value) ? value : null);
    }

    private static IEnumerable<(string Key, string Path)> ReadPaths(Func<string, string?> readValue, string name)
    {
        if (!int.TryParse(readValue($"{Section}\\{name}Count"), out int count))
        {
            yield break;
        }

        for (int i = 0; i < count; i++)
        {
            string key = $"{Section}\\{name}{i}";
            string? path = readValue(key);
            if (!string.IsNullOrWhiteSpace(path))
            {
                yield return (key, path!.Trim());
            }
        }
    }
}