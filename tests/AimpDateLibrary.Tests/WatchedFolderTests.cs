using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using AimpDateLibrary.Models;
using AimpDateLibrary.Services;
using AimpDateLibrary.UI;
using Xunit;

namespace AimpDateLibrary.Tests;

public sealed class WatchedFolderTests : IDisposable
{
    private const string Section = "MusicLibrary.TAIMPMLLocalDataStorage.SearchOptions";
    private static readonly DateTime Target = new(2026, 12, 27);
    private static readonly DateTime Older = new(2025, 3, 1);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "AimpDateLibrary.Tests." + Guid.NewGuid().ToString("N"));

    public WatchedFolderTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class NoLaunch : IPlaylistLauncher
    {
        public event Action<PlaylistLaunchResult>? LaunchCompleted { add { } remove { } }

        public PlaylistLaunchResult CreatePlaylistAndPlay(string playlistName, IReadOnlyList<string> paths) =>
            new(true, playlistName, paths.Count);
    }

    private string AddFile(string relativePath, DateTime date, string content = "")
    {
        string path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        File.SetCreationTime(path, date.AddHours(19));
        File.SetLastWriteTime(path, date.AddHours(20));
        return path;
    }

    private void AgeFolders()
    {
        foreach (var folder in Directory.GetDirectories(_root, "*", SearchOption.AllDirectories))
        {
            Directory.SetCreationTime(folder, Older);
            Directory.SetLastWriteTime(folder, Older);
        }
    }

    private WatchedFolders Watch(bool subfolders = true, params string[] excluded) =>
        new([new WatchedFolder(_root + "\\", subfolders)], excluded);

    private DateFilterResult Filter(params string[] registered)
    {
        AgeFolders();
        return new DateLibraryFilterService(new WindowsFileSystemMetadataProvider()).FilterByDate(
            registered, Target, DateFilterMode.CreationTime, default, WatchedFolderScanner.Scan(Watch(), null).Files);
    }

    private static string[] Names(DateFilterResult result) =>
        [.. result.RootFolders.SelectMany(f => f.Children).Select(c => c.Name)];

    [Fact]
    public void ReadFromIni_ReadsFoldersAndSubfolderFlag()
    {
        // Так настройки выглядят в настоящем AIMP.ini: UTF-16, Recursive записан только для снятого флажка.
        string ini = Path.Combine(_root, "AIMP.ini");
        File.WriteAllLines(ini,
        [
            "[Other]", "SearchPath0=X:\\Wrong\\",
            $"[{Section}]", "SearchPathCount=2", "ExcludedPathCount=1",
            "SearchPath0=E:\\Music\\", "SearchPath1=Z:\\Shared Music\\", "SearchPath2=Y:\\Stale\\",
            "ExcludedPath0=E:\\Music\\Temp\\", "SearchPath1.Recursive=0"
        ], Encoding.Unicode);

        var watched = WatchedFolders.ReadFromIni(ini);

        Assert.Equal(new[] { "E:\\Music\\", "Z:\\Shared Music\\" }, watched.Folders.Select(f => f.Path));
        Assert.Equal(new[] { true, false }, watched.Folders.Select(f => f.IncludeSubfolders));
        Assert.Equal(new[] { "E:\\Music\\Temp\\" }, watched.Excluded);
    }

    [Fact]
    public void Scan_RespectsSubfoldersExclusionsAndExtensions()
    {
        string top = AddFile("top.mp3", Target);
        string nested = AddFile(@"A\B\nested.flac", Target);
        AddFile(@"Skip\hidden.flac", Target);
        AddFile(@"A\Cover.jpg", Target);

        var all = WatchedFolderScanner.Scan(Watch(true, Path.Combine(_root, "Skip") + "\\"), null);
        Assert.Equal(new[] { nested, top }.OrderBy(p => p), all.Files.Keys.OrderBy(p => p));
        Assert.Equal(Target.AddHours(20), all.Files[top].Get(DateFilterMode.LastWriteTime));
        Assert.Equal(Target.AddHours(19), all.Files[top].Get(DateFilterMode.CreationTime));

        var topOnly = WatchedFolderScanner.Scan(Watch(subfolders: false), null);
        Assert.Equal(new[] { top }, topOnly.Files.Keys);
    }

    [Fact]
    public void Scan_ReportsUnavailableFolderAndContinues()
    {
        string file = AddFile("a.mp3", Target);
        string missing = Path.Combine(_root, "missing");
        var watched = new WatchedFolders([new WatchedFolder(missing, true), new WatchedFolder(_root, true)], []);

        var result = WatchedFolderScanner.Scan(watched, null);

        Assert.Equal(new[] { missing }, result.UnavailableFolders);
        Assert.Equal(new[] { file }, result.Files.Keys);
    }

    [Fact]
    public void Filter_FindsFilesThatAimpHasNotScannedYet()
    {
        string known = AddFile(@"Album\01.flac", Target);
        AddFile(@"Album\02.flac", Target);
        AddFile(@"Album\03.flac", Older);

        var result = Filter(known);

        var children = Assert.Single(result.RootFolders).Children;
        Assert.Equal(new[] { "01.flac", "02.flac" }, children.Select(c => c.Name));
        Assert.Equal("за дату", children[0].BadgeText);
        Assert.Equal("за дату, ещё нет в фонотеке", children[1].BadgeText);
        Assert.Equal(3, result.TotalFiles);
        Assert.Equal(2, result.NewFilesCount);
    }

    private const string ImageCue = "FILE \"album.wav\" WAVE\r\n  TRACK 01 AUDIO\r\n  TRACK 02 AUDIO\r\n";

    [Fact]
    public void Filter_NewAlbumImage_IsShownOnceThroughItsCue()
    {
        AddFile(@"Image\album.flac", Target);
        AddFile(@"Image\album.cue", Older, ImageCue);

        Assert.Equal(new[] { "album.cue" }, Names(Filter()));
    }

    [Fact]
    public void Filter_ImageOfRegisteredCue_IsNotAddedTwice()
    {
        AddFile(@"Image\album.flac", Target);
        string cue = AddFile(@"Image\album.cue", Target, ImageCue);

        Assert.Equal(new[] { "album.cue" }, Names(Filter(cue)));
    }

    [Fact]
    public void Filter_CueForSeparateTracks_IsIgnored()
    {
        AddFile(@"Tracks\01.flac", Target);
        AddFile(@"Tracks\02.flac", Target);
        AddFile(@"Tracks\album.cue", Target, "FILE \"01.flac\" WAVE\r\n TRACK 01 AUDIO\r\nFILE \"02.flac\" WAVE\r\n TRACK 02 AUDIO\r\n");

        Assert.Equal(new[] { "01.flac", "02.flac" }, Names(Filter()));
    }

    [Fact]
    public async Task ViewModel_LoadsFromWatchedFoldersEvenWhenLibraryIsEmpty()
    {
        string file = AddFile(@"Album\01.flac", Target);
        AgeFolders();
        string missing = Path.Combine(_root, "missing");
        var watched = new WatchedFolders([new WatchedFolder(_root, true), new WatchedFolder(missing, true)], []);
        using var vm = new DateLibraryViewModel(
            _ => new AimpLibrarySnapshot([], 0, 0, 0, null, watched),
            new DateLibraryFilterService(new WindowsFileSystemMetadataProvider()),
            new NoLaunch());
        vm.SelectedDate = Target;

        await vm.LoadAsync();

        Assert.Equal(new[] { file }, vm.GetSelectedPaths());
        Assert.Contains(missing, vm.StatusMessage);
        Assert.Contains("Ещё не в фонотеке: +1", vm.SourceInfoText);
    }
}