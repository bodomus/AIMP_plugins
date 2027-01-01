using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using AimpDateLibrary.Models;
using AimpDateLibrary.Services;
using AimpDateLibrary.UI;
using Xunit;

namespace AimpDateLibrary.Tests;

public sealed class DateLibraryViewModelTests
{
    private sealed class StubFileSystem : IFileSystemMetadataProvider
    {
        private readonly DateTime _matchDate;

        public StubFileSystem(DateTime matchDate) => _matchDate = matchDate;

        public bool FileExists(string path) => true;

        public bool DirectoryExists(string path) => true;

        public DateTime? GetFileDate(string path, DateFilterMode mode) => _matchDate;

        public DateTime? GetDirectoryDate(string path, DateFilterMode mode) => new DateTime(2020, 1, 1);
    }

    private sealed class RecordingPlaylistLauncher : IPlaylistLauncher
    {
        public event Action<PlaylistLaunchResult>? LaunchCompleted;

        public PlaylistLaunchResult? NextResult { get; set; }

        public void Complete(PlaylistLaunchResult result) => LaunchCompleted?.Invoke(result);

        public string? LastPlaylistName { get; private set; }
        public IReadOnlyList<string>? LastPaths { get; private set; }

        public PlaylistLaunchResult CreatePlaylistAndPlay(string playlistName, IReadOnlyList<string> paths)
        {
            LastPlaylistName = playlistName;
            LastPaths = paths;
            return NextResult ?? new PlaylistLaunchResult(true, playlistName, paths.Count);
        }
    }

    [Fact]
    public async Task LoadAndPlay_CreatesPlaylistWithCheckedFilesOnly()
    {
        var date = new DateTime(2026, 12, 22);
        var snapshot = new AimpLibrarySnapshot(
            filePaths: new[] { @"D:\Music\A\1.mp3", @"D:\Music\A\2.mp3" },
            fromMusicLibraryUi: 2,
            fromLocalAdb: 0,
            fromLoadedPlaylists: 0,
            localAdbPath: null);

        var launcher = new RecordingPlaylistLauncher();
        using var vm = new DateLibraryViewModel(
            _ => snapshot,
            new DateLibraryFilterService(new StubFileSystem(date)),
            launcher);

        vm.SelectedDate = date;
        await vm.LoadAsync();

        Assert.Single(vm.Folders);
        Assert.Equal(2, vm.SelectedTracksCount);
        Assert.True(vm.CanPlay);

        // Снимаем один трек и нажимаем «Проиграть»
        vm.Folders[0].Children[0].IsChecked = false;
        Assert.Equal(1, vm.SelectedTracksCount);

        vm.PlaySelected();

        Assert.Equal("Библиотека за 22.12.2026", launcher.LastPlaylistName);
        Assert.NotNull(launcher.LastPaths);
        Assert.Equal(new[] { @"D:\Music\A\2.mp3" }, launcher.LastPaths);
        Assert.Contains("воспроизведение запущено", vm.StatusMessage);

        // Пока AIMP добавляет файлы, об успехе не сообщаем; итог приходит событием.
        launcher.NextResult = new PlaylistLaunchResult(true, "П", 1, isPending: true);
        vm.PlaySelected();
        Assert.DoesNotContain("воспроизведение запущено", vm.StatusMessage);
        launcher.Complete(new PlaylistLaunchResult(false, "П", 0, "ничего не добавлено"));
        Assert.Equal("ничего не добавлено", vm.StatusMessage);
    }

    [Fact]
    public async Task SelectAll_UpdatesCountOnceForAllFolders()
    {
        var date = new DateTime(2026, 12, 22);
        var snapshot = new AimpLibrarySnapshot(
            [@"D:\Music\A\1.mp3", @"D:\Music\B\2.mp3", @"D:\Music\C\3.mp3"], 3, 0, 0, null);
        using var vm = new DateLibraryViewModel(
            _ => snapshot,
            new DateLibraryFilterService(new StubFileSystem(date)),
            new RecordingPlaylistLauncher());
        vm.SelectedDate = date;
        await vm.LoadAsync();

        int countChanges = 0;
        vm.PropertyChanged += (_, e) => countChanges += e.PropertyName == nameof(vm.SelectedTracksCount) ? 1 : 0;

        vm.UnselectAllCommand.Execute(null);
        Assert.Equal(0, vm.SelectedTracksCount);
        vm.SelectAllCommand.Execute(null);
        Assert.Equal(3, vm.SelectedTracksCount);
        Assert.Equal(2, countChanges);
    }
}
