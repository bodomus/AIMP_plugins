using System;
using System.IO;
using AimpDateLibrary.Models;

namespace AimpDateLibrary.Services;

/// <summary>
/// Реализация чтения дат файлов и папок из файловой системы Windows.
/// </summary>
public sealed class WindowsFileSystemMetadataProvider : IFileSystemMetadataProvider
{
    public bool FileExists(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            return File.Exists(path);
        }
        catch
        {
            return false;
        }
    }

    public bool DirectoryExists(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            return Directory.Exists(path);
        }
        catch
        {
            return false;
        }
    }

    public DateTime? GetFileDate(string path, DateFilterMode mode)
    {
        if (!FileExists(path))
        {
            return null;
        }

        try
        {
            return mode == DateFilterMode.CreationTime
                ? File.GetCreationTime(path)
                : File.GetLastWriteTime(path);
        }
        catch
        {
            return null;
        }
    }

    public DateTime? GetDirectoryDate(string path, DateFilterMode mode)
    {
        if (!DirectoryExists(path))
        {
            return null;
        }

        try
        {
            return mode == DateFilterMode.CreationTime
                ? Directory.GetCreationTime(path)
                : Directory.GetLastWriteTime(path);
        }
        catch
        {
            return null;
        }
    }
}
