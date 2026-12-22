using System;
using AimpDateLibrary.Models;

namespace AimpDateLibrary.Services;

/// <summary>
/// Абстракция доступа к датам файлов и папок на диске (упрощает модульное тестирование).
/// </summary>
public interface IFileSystemMetadataProvider
{
    bool FileExists(string path);

    bool DirectoryExists(string path);

    DateTime? GetFileDate(string path, DateFilterMode mode);

    DateTime? GetDirectoryDate(string path, DateFilterMode mode);
}
