using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AimpDateLibrary.Services;

/// <summary>
/// Извлекает зарегистрированные пути к локальным аудиофайлам из бинарной базы фонотеки AIMP (Local.adb).
/// Открывает файл в режиме ReadOnly с FileShare.ReadWrite, не блокируя работу AIMP.
/// </summary>
public static class LocalAdbPathExtractor
{
    private static readonly HashSet<string> DefaultAudioExtensionSet = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".flac", ".wav", ".ogg", ".oga", ".opus", ".m4a", ".m4b", ".aac",
        ".wma", ".ape", ".wv", ".alac", ".aiff", ".aif", ".aifc", ".mpc", ".mp+",
        ".mpp", ".tta", ".ac3", ".dts", ".dsf", ".dff", ".mka", ".mp2",
        ".mp1", ".mid", ".midi", ".rmi", ".kar", ".mod", ".xm", ".it", ".s3m",
        ".mtm", ".umx", ".mo3", ".tak", ".ofr", ".ofs", ".spx", ".caf", ".amr",
        ".cue", ".cda"
    };

    public static readonly IReadOnlyCollection<string> DefaultAudioExtensions = DefaultAudioExtensionSet;

    private static readonly HashSet<char> InvalidPathChars = new(new[]
    {
        '<', '>', '"', '|', '?', '*'
    });

    /// <summary>
    /// Читает файл Local.adb и возвращает уникальные пути к аудиофайлам.
    /// </summary>
    public static IReadOnlyList<string> ExtractFromFile(
        string localAdbPath,
        ISet<string>? allowedExtensions = null)
    {
        if (string.IsNullOrWhiteSpace(localAdbPath) || !File.Exists(localAdbPath))
        {
            return Array.Empty<string>();
        }

        byte[] data;
        using (var stream = new FileStream(
            localAdbPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete))
        {
            if (stream.Length == 0)
            {
                return Array.Empty<string>();
            }

            data = new byte[stream.Length];
            int totalRead = 0;
            while (totalRead < data.Length)
            {
                int read = stream.Read(data, totalRead, data.Length - totalRead);
                if (read <= 0)
                {
                    break;
                }

                totalRead += read;
            }
        }

        return ExtractFromBytes(data, allowedExtensions);
    }

    /// <summary>
    /// Извлекает пути Windows (дисковые C:\... и сетевые \\server\...) из бинарного буфера.
    /// Поддерживает строки UTF-16LE (основной формат Delphi/AIMP) и UTF-8.
    /// </summary>
    public static IReadOnlyList<string> ExtractFromBytes(
        byte[] data,
        ISet<string>? allowedExtensions = null)
    {
        if (data == null || data.Length < 8)
        {
            return Array.Empty<string>();
        }

        var extensions = allowedExtensions is { Count: > 0 }
            ? allowedExtensions
            : new HashSet<string>(DefaultAudioExtensions, StringComparer.OrdinalIgnoreCase);

        var results = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        ScanUtf16Le(data, extensions, results);
        ScanUtf8(data, extensions, results);

        var list = new List<string>(results);
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }

    /// <summary>
    /// Парсит строку расширений из IAimpServiceFileFormats (например, "*.mp3;*.flac;*.wav").
    /// </summary>
    public static HashSet<string> ParseExtensionsFilter(string? formatsFilter)
    {
        var result = new HashSet<string>(DefaultAudioExtensions, StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(formatsFilter))
        {
            return result;
        }

        var parts = formatsFilter!.Split(new[] { ';', ',', ' ', '|' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var rawPart in parts)
        {
            string trimmed = rawPart.Trim();
            int dotIndex = trimmed.LastIndexOf('.');
            if (dotIndex >= 0 && dotIndex < trimmed.Length - 1)
            {
                string ext = trimmed.Substring(dotIndex);
                if (ext.Length <= 20 && !ext.Contains("*"))
                {
                    result.Add(ext);
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Проверяет, имеет ли путь к файлу допустимое аудио-расширение (учитывая суффикс CUE-субтрека).
    /// </summary>
    public static bool IsSupportedAudioFile(string? path, ISet<string>? allowedExtensions = null)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string candidate = path!.Trim();
        int secondColon = candidate.IndexOf(':', Math.Min(2, candidate.Length));
        if (secondColon > 1)
        {
            candidate = candidate.Substring(0, secondColon);
        }

        string ext;
        try
        {
            ext = Path.GetExtension(candidate);
        }
        catch
        {
            return false;
        }

        if (string.IsNullOrEmpty(ext))
        {
            return false;
        }

        if (allowedExtensions is { Count: > 0 })
        {
            return allowedExtensions.Contains(ext);
        }

        return DefaultAudioExtensionSet.Contains(ext);
    }

    private static void ScanUtf16Le(byte[] data, ISet<string> extensions, HashSet<string> results)
    {
        int len = data.Length;
        for (int i = 0; i <= len - 8; i++)
        {
            bool isDrive = IsAsciiLetter(data[i]) && data[i + 1] == 0
                && data[i + 2] == (byte)':' && data[i + 3] == 0
                && data[i + 4] == (byte)'\\' && data[i + 5] == 0;

            bool isUnc = !isDrive
                && data[i] == (byte)'\\' && data[i + 1] == 0
                && data[i + 2] == (byte)'\\' && data[i + 3] == 0
                && IsValidUncHostStart(data[i + 4], data[i + 5]);

            if (!isDrive && !isUnc)
            {
                continue;
            }

            // Проверяем, не являемся ли мы серединой другого слова/пути (для drive-буквы).
            if (isDrive && i >= 2)
            {
                char prev = (char)(data[i - 2] | (data[i - 1] << 8));
                if (char.IsLetterOrDigit(prev) || prev == '\\' || prev == '_')
                {
                    continue;
                }
            }

            var sb = new StringBuilder(128);
            int pos = i;
            while (pos + 1 < len && sb.Length < 1024)
            {
                char ch = (char)(data[pos] | (data[pos + 1] << 8));
                if (!IsAllowedPathChar(ch, sb.Length))
                {
                    break;
                }

                sb.Append(ch);
                pos += 2;
            }

            if (TryNormalizeAudioPath(sb.ToString(), extensions, out var normalized))
            {
                results.Add(normalized);
                i = Math.Max(i, pos - 2);
            }
        }
    }

    private static void ScanUtf8(byte[] data, ISet<string> extensions, HashSet<string> results)
    {
        int len = data.Length;
        for (int i = 0; i <= len - 5; i++)
        {
            bool isDrive = IsAsciiLetter(data[i])
                && data[i + 1] == (byte)':'
                && data[i + 2] == (byte)'\\'
                && data[i + 3] != 0;

            bool isUnc = !isDrive
                && data[i] == (byte)'\\'
                && data[i + 1] == (byte)'\\'
                && IsAsciiLetterOrDigit(data[i + 2])
                && data[i + 3] != 0;

            if (!isDrive && !isUnc)
            {
                continue;
            }

            if (isDrive && i > 0)
            {
                byte prev = data[i - 1];
                if (IsAsciiLetterOrDigit(prev) || prev == (byte)'\\' || prev == (byte)'_')
                {
                    continue;
                }
            }

            int end = i;
            int maxEnd = Math.Min(len, i + 1024);
            while (end < maxEnd)
            {
                byte b = data[end];
                if (b < 0x20 || b == 0x7F || b == (byte)'<' || b == (byte)'>' || b == (byte)'"' || b == (byte)'|' || b == (byte)'?' || b == (byte)'*')
                {
                    break;
                }

                // Не допускаем двоеточие после позиции 1
                if (b == (byte)':' && (end - i) != 1)
                {
                    break;
                }

                end++;
            }

            if (end - i < 6)
            {
                continue;
            }

            string candidate;
            try
            {
                candidate = Encoding.UTF8.GetString(data, i, end - i);
            }
            catch
            {
                continue;
            }

            if (TryNormalizeAudioPath(candidate, extensions, out var normalized))
            {
                results.Add(normalized);
                i = Math.Max(i, end - 1);
            }
        }
    }

    private static bool TryNormalizeAudioPath(string raw, ISet<string> extensions, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw) || raw.Length < 6)
        {
            return false;
        }

        // Обрезаем хвостовой мусор, если сразу после известного аудио-расширения идут случайные байты следующей записи.
        string candidate = raw.TrimEnd();
        int lastSlash = candidate.LastIndexOf('\\');
        if (lastSlash < 2 || lastSlash >= candidate.Length - 2)
        {
            return false;
        }

        string fileNamePart = candidate.Substring(lastSlash + 1);
        int dotIndex = fileNamePart.LastIndexOf('.');
        if (dotIndex <= 0)
        {
            return false;
        }

        string rawExt = fileNamePart.Substring(dotIndex);
        if (!extensions.Contains(rawExt))
        {
            // Пробуем найти префиксное совпадение с известным расширением (на случай склеенной следующей строки).
            string? matchedExt = null;
            foreach (var ext in extensions)
            {
                if (rawExt.Length > ext.Length && rawExt.StartsWith(ext, StringComparison.OrdinalIgnoreCase))
                {
                    if (matchedExt == null || ext.Length > matchedExt.Length)
                    {
                        matchedExt = ext;
                    }
                }
            }

            if (matchedExt == null)
            {
                return false;
            }

            int keepLength = lastSlash + 1 + dotIndex + matchedExt.Length;
            candidate = candidate.Substring(0, keepLength);
        }

        // Отсекаем CUE-подтреки вида "album.cue:1" не попадают из-за запрета двоеточия,
        // а также проверяем корректность синтаксиса пути.
        try
        {
            string? dir = Path.GetDirectoryName(candidate);
            string file = Path.GetFileName(candidate);
            if (string.IsNullOrWhiteSpace(dir) || string.IsNullOrWhiteSpace(file))
            {
                return false;
            }

            normalized = candidate;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsAllowedPathChar(char ch, int currentLength)
    {
        if (ch < 0x20 || ch == 0x7F || ch == 0xFFFD || char.IsSurrogate(ch))
        {
            return false;
        }

        if (InvalidPathChars.Contains(ch))
        {
            return false;
        }

        if (ch == ':' && currentLength != 1)
        {
            return false;
        }

        return true;
    }

    private static bool IsAsciiLetter(byte b) => (b >= (byte)'A' && b <= (byte)'Z') || (b >= (byte)'a' && b <= (byte)'z');

    private static bool IsAsciiLetterOrDigit(byte b) => IsAsciiLetter(b) || (b >= (byte)'0' && b <= (byte)'9');

    private static bool IsValidUncHostStart(byte low, byte high) => high == 0 && IsAsciiLetterOrDigit(low);
}
