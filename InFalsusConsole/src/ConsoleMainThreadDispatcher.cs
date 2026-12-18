using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using UnityEngine;

namespace InFalsusConsole;

public sealed class ConsoleMainThreadDispatcher : MonoBehaviour
{
    private static readonly ConcurrentQueue<Action> Pending = new();
    private static int _mainThreadId = -1;
    private static volatile bool _ready;

    internal static bool IsReady => _ready;

    internal static void Attach(ConsoleMainThreadDispatcher instance)
    {
        _mainThreadId = Thread.CurrentThread.ManagedThreadId;
        _ready = instance != null;
    }

    private void Awake()
    {
        if (_mainThreadId == -1)
            _mainThreadId = Thread.CurrentThread.ManagedThreadId;
        _ready = true;
    }

    private void Update()
    {
        while (Pending.TryDequeue(out var action))
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                NativeConsoleRuntime.LogError("主线程命令执行异常: " + ex);
            }
        }
    }

    private void OnApplicationQuit()
    {
        NativeConsoleRuntime.Shutdown();
    }

    private void OnDestroy()
    {
        if (_mainThreadId == Thread.CurrentThread.ManagedThreadId)
            _ready = false;
        NativeConsoleRuntime.Shutdown();
    }

    /// <summary>
    /// 从控制台输入循环调用：把操作异步投递到主线程并等待完成，
    /// 输入线程不阻塞等待。若当前已在主线程或 dispatcher 尚未初始化则直接执行。
    /// </summary>
    internal static Task InvokeAsync(Action action)
    {
        if (action == null)
            return Task.CompletedTask;

        if (!_ready || _mainThreadId == -1 || Thread.CurrentThread.ManagedThreadId == _mainThreadId)
        {
            try
            {
                action();
                return Task.CompletedTask;
            }
            catch (Exception ex)
            {
                return Task.FromException(ex);
            }
        }

        var tcs = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
        Pending.Enqueue(() =>
        {
            try
            {
                action();
                tcs.TrySetResult(null);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });
        return tcs.Task;
    }

    /// <summary>同步版本，保留给需要阻塞等待主线程结果的调用方。</summary>
    internal static void Invoke(Action action)
    {
        InvokeAsync(action).GetAwaiter().GetResult();
    }
}
