using HarmonyLib;

namespace InFalsusCustomResourcesPatcher.Listeners.Logic;

/// <summary>
/// 由其他 Listener 的激活状态推导自身状态。
/// 只在自身条件满足时调用一次 SetActive(true)，不会调用 SetActive(false)。
/// 因此只适合 AND / OR 这类单调逻辑。
/// </summary>
public abstract class LogicListener : BaseListener
{
    private readonly object _stateLock = new();

    private int _activatedCount;
    private int _sourceCount;
    private bool _initializing;
    private bool _patched;
    private bool _hasActivated;

    /// <summary>
    /// 注册依赖的 Listener。每调用一次 AddSource，就增加一个依赖。
    /// </summary>
    protected abstract void RegisterSources(Action onSourceActivated);

    /// <summary>
    /// 根据当前已激活的依赖数和依赖总数判断自身是否满足激活条件。
    /// </summary>
    protected abstract bool IsSatisfied(int activatedCount, int sourceCount);

    protected void AddSource<T>(Action onSourceActivated) where T : BaseListener
    {
        AddSource(typeof(T), onSourceActivated);
    }

    protected void AddSource(Type listenerType, Action onSourceActivated)
    {
        lock (_stateLock)
            _sourceCount++;

        BaseListener.Listen(listenerType, onSourceActivated);
    }

    protected override void Patch(Harmony harmony, Action<bool> setActive)
    {
        if (_patched)
            return;

        _patched = true;
        _initializing = true;

        try
        {
            RegisterSources(() =>
            {
                bool shouldActivate;

                lock (_stateLock)
                {
                    _activatedCount++;
                    shouldActivate = !_initializing &&
                                     !_hasActivated &&
                                     IsSatisfied(_activatedCount, _sourceCount);
                }

                if (shouldActivate)
                    Activate(setActive);
            });
        }
        finally
        {
            _initializing = false;
        }

        bool initiallySatisfied;

        lock (_stateLock)
        {
            initiallySatisfied = !_hasActivated &&
                                 IsSatisfied(_activatedCount, _sourceCount);
        }

        if (initiallySatisfied)
            Activate(setActive);
    }

    private void Activate(Action<bool> setActive)
    {
        lock (_stateLock)
        {
            if (_hasActivated)
                return;

            _hasActivated = true;
        }

        setActive(true);
    }
}
