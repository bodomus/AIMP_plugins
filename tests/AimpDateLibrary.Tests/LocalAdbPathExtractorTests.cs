using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AimpDateLibrary.Services;
using Xunit;

namespace AimpDateLibrary.Tests;

public sealed class LocalAdbPathExtractorTests
{
    [Fact]
    public void ExtractFromBytes_FindsUtf16LeCyrillicAndUtf8AndUncPaths()
    {
        using var ms = new MemoryStream();

        void WriteBytes(byte[] bytes) => ms.Write(bytes, 0, bytes.Length);

        // Заголовок ADLMEMDB + произвольные бинарные байты
        WriteBytes(Encoding.ASCII.GetBytes("ADLMEMDB"));
        WriteBytes(new byte[] { 0x01, 0x00, 0x00, 0x00, 0x00, 0x00 });

        // UTF-16LE путь с кириллицей
        WriteBytes(Encoding.Unicode.GetBytes(@"D:\Музыка\Рок\01 - Трек.flac"));
        WriteBytes(new byte[] { 0x00, 0x00, 0x10, 0x00 });

        // UTF-16LE путь, после расширения которого приклеены байты без нуль-терминатора
        WriteBytes(Encoding.Unicode.GetBytes(@"C:\Audio\Mix.mp3ExtraData"));
        WriteBytes(new byte[] { 0x00, 0x00 });

        // UTF-8 путь
        WriteBytes(Encoding.UTF8.GetBytes(@"E:\Electronic\Set 2026.ogg"));
        WriteBytes(new byte[] { 0x00, 0x00 });

        // UNC путь в UTF-16LE
        WriteBytes(Encoding.Unicode.GetBytes(@"\\NAS\Music\Jazz\Blue.wav"));
        WriteBytes(new byte[] { 0x00, 0x00 });

        // Неаудио-файл (должен быть проигнорирован)
        WriteBytes(Encoding.Unicode.GetBytes(@"C:\Windows\System32\kernel32.dll"));
        WriteBytes(new byte[] { 0x00, 0x00 });

        var paths = LocalAdbPathExtractor.ExtractFromBytes(ms.ToArray());

        Assert.Contains(@"D:\Музыка\Рок\01 - Трек.flac", paths);
        Assert.Contains(@"C:\Audio\Mix.mp3", paths);
        Assert.Contains(@"E:\Electronic\Set 2026.ogg", paths);
        Assert.Contains(@"\\NAS\Music\Jazz\Blue.wav", paths);
        Assert.DoesNotContain(paths, p => p.EndsWith(".dll"));
        Assert.Equal(4, paths.Count);
    }

    private static byte[] LibraryRecord(byte drive, string tail)
    {
        // Структура взята из настоящего Local.adb.
        var bytes = new List<byte> { 0x00, 0x02, drive, 0x13, 0x78, 0x56, 0x34, 0x12, 0, 0, 0, 0, 0x02, 0x05, 0x06 };
        bytes.Add((byte)tail.Length);
        bytes.Add((byte)(tail.Length >> 8));
        bytes.AddRange(Encoding.Unicode.GetBytes(tail));
        bytes.AddRange(new byte[] { 0x13, 0xEA, 0xFF, 0xD3, 0x01, 0, 0, 0, 0 });
        return bytes.ToArray();
    }

    [Theory]
    [InlineData(68)] // 'D'
    [InlineData(97)] // 'a'
    [InlineData(43)] // не буква
    [InlineData(300)] // длина занимает два байта
    public void ExtractFromBytes_LibraryRecord_TakesDriveFromRecordNotFromLength(int length)
    {
        string tail = @":\Music\" + new string('x', length - 12) + ".mp3";
        Assert.Equal(length, tail.Length);

        var paths = LocalAdbPathExtractor.ExtractFromBytes(LibraryRecord((byte)'E', tail));

        Assert.Equal("E" + tail, Assert.Single(paths));
    }

    [Fact]
    public void ExtractFromBytes_LibraryRecord_StripsSubtracksAndMergesThem()
    {
        var data = LibraryRecord((byte)'E', @":\Music\Album.cue:0")
            .Concat(LibraryRecord((byte)'E', @":\Music\Album.cue:11"))
            .Concat(LibraryRecord((byte)'J', @":\Music\Disc.iso:area1_00"))
            .Concat(LibraryRecord((byte)'E', @":\Video\Clip.mkv"))
            .ToArray();

        var paths = LocalAdbPathExtractor.ExtractFromBytes(data, LocalAdbPathExtractor.ParseExtensionsFilter("*.iso"));

        Assert.Equal(new[] { @"E:\Music\Album.cue", @"J:\Music\Disc.iso" }, paths);
    }

    [Fact]
    public void ExtractFromBytes_LibraryRecordWithoutDrive_IsSkipped()
    {
        string tail = @":\Music\" + new string('x', 68 - 12) + ".mp3";

        Assert.Empty(LocalAdbPathExtractor.ExtractFromBytes(LibraryRecord(0, tail)));
    }

    [Fact]
    public void ExtractFromBytes_KeepsEmojiInPaths()
    {
        var data = LibraryRecord((byte)'E', ":\\Music\\\U0001F600 Hit.mp3")
            .Concat(Encoding.Unicode.GetBytes("D:\\Music\\\U0001F3B5 Song.flac"))
            .Concat(new byte[] { 0, 0 })
            .ToArray();

        var paths = LocalAdbPathExtractor.ExtractFromBytes(data);

        Assert.Equal(new[] { "D:\\Music\\\U0001F3B5 Song.flac", "E:\\Music\\\U0001F600 Hit.mp3" }, paths);
    }

    [Fact]
    public void ParseExtensionsFilter_IncludesCustomExtensionsFromAimp()
    {
        var exts = LocalAdbPathExtractor.ParseExtensionsFilter("*.mp3;*.flac;*.customaudio");

        Assert.Contains(".mp3", exts);
        Assert.Contains(".flac", exts);
        Assert.Contains(".customaudio", exts);
    }

    [Fact]
    public void IsSupportedAudioFile_RejectsNonAudioAndAcceptsCueSubtrack()
    {
        Assert.True(LocalAdbPathExtractor.IsSupportedAudioFile(@"D:\Music\track.flac"));
        Assert.True(LocalAdbPathExtractor.IsSupportedAudioFile(@"D:\Music\album.cue:01"));
        Assert.False(LocalAdbPathExtractor.IsSupportedAudioFile(@"D:\Music\cover.jpg"));
        Assert.False(LocalAdbPathExtractor.IsSupportedAudioFile(@"D:\Music\video.mp4"));
        Assert.False(LocalAdbPathExtractor.IsSupportedAudioFile(@"D:\Music\Folder"));
    }
}
