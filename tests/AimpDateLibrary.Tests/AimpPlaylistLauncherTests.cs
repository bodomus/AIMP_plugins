using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
using System.Windows.Threading;
using AIMP.SDK;
using AIMP.SDK.Player;
using AIMP.SDK.Playlist;
using AIMP.SDK.Playlist.Objects;
using AimpDateLibrary.Services;
using Xunit;

namespace AimpDateLibrary.Tests;

public sealed class AimpPlaylistLauncherTests
{
    /// <summary>Подменяет большие интерфейсы AIMP SDK: отвечает только на заданные методы.</summary>
    private sealed class Fake<T>(Dictionary<string, Func<MethodInfo, object?>> handlers) : RealProxy(typeof(T))
    {
        public static T Of(Dictionary<string, Func<MethodInfo, object?>> handlers) =>
            (T)new Fake<T>(handlers).GetTransparentProxy();

        public override IMessage Invoke(IMessage msg)
        {
            var call = (IMethodCallMessage)msg;
            var method = (MethodInfo)call.MethodBase;
            if (method.DeclaringType == typeof(object))
            {
                // Activator запрашивает тип аргумента, чтобы выбрать конструктор результата.
                return new ReturnMessage(method.Name == nameof(GetType) ? typeof(T) : null, null, 0, call.LogicalCallContext, call);
            }

            return handlers.TryGetValue(method.Name, out var handler)
                ? new ReturnMessage(handler(method), null, 0, call.LogicalCallContext, call)
                : new ReturnMessage(new NotSupportedException(method.Name), call);
        }
    }

    /// <summary>Создаёт AimpActionResult или AimpActionResult&lt;T&gt; того типа, который возвращает метод.</summary>
    private static object Result(MethodInfo method, ActionResultType type, object? value = null) =>
        method.ReturnType.IsGenericType
            ? Activator.CreateInstance(method.ReturnType, type, value)!
            : Activator.CreateInstance(method.ReturnType, type)!;

    private static PlaylistLaunchResult Launch(Func<int> itemCount, ActionResultType playResult, bool hasPlayer = true)
    {
        var item = Fake<IAimpPlaylistItem>.Of([]);
        var playlist = Fake<IAimpPlaylist>.Of(new()
        {
            ["BeginUpdate"] = m => Result(m, ActionResultType.OK),
            ["EndUpdate"] = m => Result(m, ActionResultType.OK),
            ["AddList"] = m => Result(m, ActionResultType.OK),
            ["GetItemCount"] = _ => itemCount(),
            ["GetItem"] = m => Result(m, ActionResultType.OK, item)
        });
        var manager = Fake<IAimpServicePlaylistManager>.Of(new()
        {
            ["CreatePlaylist"] = m => Result(m, ActionResultType.OK, playlist),
            ["SetActivePlaylist"] = m => Result(m, ActionResultType.OK)
        });
        var service = Fake<IAimpServicePlayer>.Of(new() { ["Play"] = m => Result(m, playResult) });
        var player = Fake<IAimpPlayer>.Of(new()
        {
            ["get_ServicePlaylistManager"] = _ => manager,
            ["get_ServicePlayer"] = _ => hasPlayer ? service : null
        });

        string folder = Path.Combine(Path.GetTempPath(), "AimpDateLibrary.Tests." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string track = Path.Combine(folder, "1.mp3");
            File.WriteAllText(track, string.Empty);

            var launcher = new AimpPlaylistLauncher(player) { AsyncPollMaxAttempts = 3 };
            PlaylistLaunchResult? completed = null;
            var frame = new DispatcherFrame();
            launcher.LaunchCompleted += result =>
            {
                completed = result;
                frame.Continue = false;
            };

            var first = launcher.CreatePlaylistAndPlay("Тест", [track]);
            if (!first.IsPending)
            {
                return first;
            }

            // Прокручиваем очередь сообщений, пока не сработает таймер ожидания.
            Dispatcher.PushFrame(frame);
            return completed!;
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Success_WhenTracksAddedAndPlaybackStarted()
    {
        var result = Launch(itemCount: () => 2, ActionResultType.OK);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal(2, result.AddedCount);
    }

    [Fact]
    public void Failure_WhenAimpAddedNothing()
    {
        var result = Launch(itemCount: () => 0, ActionResultType.OK);

        Assert.False(result.Success);
        Assert.Contains("не добавил ни одного файла", result.ErrorMessage);
    }

    [Fact]
    public void Failure_WhenPlayReturnsError()
    {
        var result = Launch(itemCount: () => 2, ActionResultType.Fail);

        Assert.False(result.Success);
        Assert.Contains("воспроизведение не запустилось", result.ErrorMessage);
    }

    [Fact]
    public void Failure_WhenPlayerServiceUnavailable()
    {
        var result = Launch(itemCount: () => 2, ActionResultType.OK, hasPlayer: false);

        Assert.False(result.Success);
        Assert.Contains("недоступен", result.ErrorMessage);
    }

    [Fact]
    public void PendingLaunch_ReportsSuccessOnceTracksAppear()
    {
        int polls = 0;
        var result = Launch(itemCount: () => polls++ == 0 ? 0 : 2, ActionResultType.OK);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.False(result.IsPending);
        Assert.Equal(2, result.AddedCount);
    }
}
