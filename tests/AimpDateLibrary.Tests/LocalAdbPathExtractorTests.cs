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
