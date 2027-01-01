using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace AimpDateLibrary.Services;

/// <summary>
/// Определяет, какой файл-образ альбома размечает CUE, чтобы не добавлять один альбом дважды.
/// </summary>
public static class CueSheet
{
    private static readonly Regex FileLine = new(
        @"^\s*FILE\s+(?:""(?<name>[^""]+)""|(?<name>\S+))", RegexOptions.Multiline | RegexOptions.IgnoreCase);

    private static readonly Regex TrackLine = new(@"^\s*TRACK\s+\d+", RegexOptions.Multiline | RegexOptions.IgnoreCase);

    public static string? ReadText(string cuePath)
    {
        try
        {
            byte[] data = File.ReadAllBytes(cuePath);
            try
            {
                using var reader = new StreamReader(new MemoryStream(data), new UTF8Encoding(false, throwOnInvalidBytes: true));
                return reader.ReadToEnd();
            }
            catch (DecoderFallbackException)
            {
                // Старые CUE обычно сохранены в ANSI-кодировке системы.
                return Encoding.Default.GetString(data);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Возвращает файл-образ из той же папки или null, если CUE описывает отдельные файлы либо образа рядом нет.
    /// </summary>
    public static string? FindImage(string cuePath, string? cueText, IReadOnlyCollection<string> audioFiles)
    {
        if (cueText == null)
        {
            return null;
        }

        var fileLines = FileLine.Matches(cueText);
        if (fileLines.Count != 1 || TrackLine.Matches(cueText).Count < 2)
        {
            return null;
        }

        string name = fileLines[0].Groups["name"].Value;
        name = name.Substring(name.LastIndexOfAny(['\\', '/']) + 1);

        // В CUE часто остаётся "album.wav", хотя рядом лежит сжатый "album.flac".
        return audioFiles.FirstOrDefault(f => HasName(Path.GetFileName(f), name))
            ?? audioFiles.FirstOrDefault(f => HasName(Path.GetFileNameWithoutExtension(f), WithoutExtension(name)))
            ?? audioFiles.FirstOrDefault(f => HasName(Path.GetFileNameWithoutExtension(f), Path.GetFileNameWithoutExtension(cuePath)));
    }

    private static bool HasName(string actual, string expected) =>
        string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);

    private static string WithoutExtension(string name)
    {
        int dot = name.LastIndexOf('.');
        return dot > 0 ? name.Substring(0, dot) : name;
    }
}