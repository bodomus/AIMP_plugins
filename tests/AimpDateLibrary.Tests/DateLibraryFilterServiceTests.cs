using System;
using System.Collections.Generic;
using System.Linq;
using AimpDateLibrary.Models;
using AimpDateLibrary.Services;
using Xunit;

namespace AimpDateLibrary.Tests;

public sealed class DateLibraryFilterServiceTests
{
    private sealed class FakeFileSystem : IFileSystemMetadataProvider
    {
        public Dictionary<string, (DateTime LastWrite, DateTime Creation)> Files { get; } =
            new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, (DateTime LastWrite, DateTime Creation)> Directories { get; } =
            new(StringComparer.OrdinalIgnoreCase);

        public bool FileExists(string path) => Files.ContainsKey(path);

        public bool DirectoryExists(string path) => Directories.ContainsKey(path);

        public DateTime? GetFileDate(string path, DateFilterMode mode)
        {
            if (!Files.TryGetValue(path, out var dates))
            {
                return null;
            }

            return mode == DateFilterMode.CreationTime ? dates.Creation : dates.LastWrite;
        }

        public DateTime? GetDirectoryDate(string path, DateFilterMode mode)
        {
            if (!Directories.TryGetValue(path, out var dates))
            {
                return null;
            }

            return mode == DateFilterMode.CreationTime ? dates.Creation : dates.LastWrite;
        }
    }

    [Fact]
    public void FilterByDate_LastWriteTime_MatchesFilesAndGroupsByFolder()
    {
        var fs = new FakeFileSystem();
        var target = new DateTime(2026, 12, 22);
        var older = new DateTime(2026, 11, 10);

        fs.Directories[@"D:\Music\Rock"] = (older, older);
        fs.Files[@"D:\Music\Rock\01.flac"] = (target.AddHours(10), older);
        fs.Files[@"D:\Music\Rock\02.flac"] = (target.AddHours(14), older);
        fs.Files[@"D:\Music\Rock\03.flac"] = (older, older);

        fs.Directories[@"D:\Music\Old"] = (older, older);
        fs.Files[@"D:\Music\Old\song.mp3"] = (older, older);

        var service = new DateLibraryFilterService(fs);
        var result = service.FilterByDate(
            new[]
            {
                @"D:\Music\Rock\02.flac",
                @"D:\Music\Rock\01.flac",
                @"D:\Music\Rock\03.flac",
                @"D:\Music\Old\song.mp3",
                @"D:\Music\Rock\01.flac", // дубликат
                "https://stream.example.com/radio.mp3" // сетевой поток — игнорируется
            },
            target,
            DateFilterMode.LastWriteTime);

        Assert.Equal(4, result.TotalRegisteredFiles);
        Assert.Equal(1, result.MatchedFoldersCount);
        Assert.Equal(0, result.DirectMatchedFoldersCount);
        Assert.Equal(2, result.MatchedFilesCount);

        var folder = Assert.Single(result.RootFolders);
        Assert.Equal(@"D:\Music\Rock", folder.FullPath);
        Assert.False(folder.MatchedDirectly);
        Assert.Equal(new[] { "01.flac", "02.flac" }, folder.Children.Select(c => c.Name).ToArray());
    }

    [Fact]
    public void FilterByDate_CreationTimeMode_SwitchesDateCriterion()
    {
        var fs = new FakeFileSystem();
        var target = new DateTime(2026, 12, 22);
        var older = new DateTime(2025, 5, 1);

        fs.Directories[@"D:\Music\NewDownload"] = (older, older);
        // Дата изменения старая (из архива), но дата создания на диске — сегодняшняя.
        fs.Files[@"D:\Music\NewDownload\track.mp3"] = (older, target.AddHours(9));

        var service = new DateLibraryFilterService(fs);

        var byLastWrite = service.FilterByDate(
            new[] { @"D:\Music\NewDownload\track.mp3" },
            target,
            DateFilterMode.LastWriteTime);
        Assert.Empty(byLastWrite.RootFolders);

        var byCreation = service.FilterByDate(
            new[] { @"D:\Music\NewDownload\track.mp3" },
            target,
            DateFilterMode.CreationTime);
        var folder = Assert.Single(byCreation.RootFolders);
        Assert.Single(folder.Children);
        Assert.Equal("track.mp3", folder.Children[0].Name);
    }

    [Fact]
    public void FilterByDate_FolderSavedOnTargetDate_IncludesFolderAndItsRegisteredFiles()
    {
        var fs = new FakeFileSystem();
        var target = new DateTime(2026, 12, 22);
        var older = new DateTime(2024, 3, 15);

        fs.Directories[@"D:\Music\JazzAlbum"] = (target.AddHours(18), older);
        fs.Files[@"D:\Music\JazzAlbum\a.flac"] = (older, older);
        fs.Files[@"D:\Music\JazzAlbum\b.flac"] = (older, older);

        var service = new DateLibraryFilterService(fs);
        var result = service.FilterByDate(
            new[]
            {
                @"D:\Music\JazzAlbum\a.flac",
                @"D:\Music\JazzAlbum\b.flac"
            },
            target,
            DateFilterMode.LastWriteTime);

        Assert.Equal(1, result.MatchedFoldersCount);
        Assert.Equal(1, result.DirectMatchedFoldersCount);
        Assert.Equal(2, result.MatchedFilesCount);

        var folder = Assert.Single(result.RootFolders);
        Assert.True(folder.MatchedDirectly);
        Assert.Equal("папка сохранена за дату", folder.BadgeText);
        Assert.Equal(2, folder.Children.Count);
        Assert.All(folder.Children, child => Assert.False(child.MatchedDirectly));
    }

    [Fact]
    public void FilterByDate_StripsCueSubtrackSuffixAndSkipsMissingFiles()
    {
        var fs = new FakeFileSystem();
        var target = new DateTime(2026, 12, 22);
        var older = new DateTime(2024, 1, 1);

        fs.Directories[@"D:\Music\Live"] = (older, older);
        fs.Files[@"D:\Music\Live\concert.cue"] = (target.AddHours(12), older);

        var service = new DateLibraryFilterService(fs);
        var result = service.FilterByDate(
            new[]
            {
                @"D:\Music\Live\concert.cue:01",
                @"D:\Music\Live\concert.cue:02",
                @"D:\Music\Live\deleted.mp3"
            },
            target,
            DateFilterMode.LastWriteTime);

        var folder = Assert.Single(result.RootFolders);
        var child = Assert.Single(folder.Children);
        Assert.Equal(@"D:\Music\Live\concert.cue", child.FullPath);
    }

    [Fact]
    public void FilterByDate_FolderMatchedByDateWithNoExistingFiles_DoesNotEmitEmptyFolder()
    {
        var fs = new FakeFileSystem();
        var target = new DateTime(2026, 12, 22);
        var older = new DateTime(2024, 1, 1);

        fs.Directories[@"D:\Music\EmptyNow"] = (target, older);

        var service = new DateLibraryFilterService(fs);
        var result = service.FilterByDate(
            new[] { @"D:\Music\EmptyNow\missing.mp3" },
            target,
            DateFilterMode.LastWriteTime);

        Assert.Empty(result.RootFolders);
        Assert.Equal(0, result.MatchedFilesCount);
    }
}
