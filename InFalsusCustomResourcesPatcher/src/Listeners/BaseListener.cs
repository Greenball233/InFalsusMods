using System.Reflection;
using HarmonyLib;
using InFalsusCustomResourcesPatcher.Listeners.Logic;

namespace InFalsusCustomResourcesPatcher.Listeners;

public abstract class BaseListener
{
    private static readonly Dictionary<Type, BaseListener> listeners = new();

    private object _lock = new();
    private bool _isActivated = false;
    private event Action OnActivated;

    public static void RegisterAllListeners(Harmony harmony)
    {
        foreach (BaseListener listener in listeners.Values.OrderByDescending(l => l.GetPatchPriority()))
        {
            try
            {
                listener.Patch(harmony, listener.SetActive);
            }
            catch (Exception e)
            {
                Plugin.Instance.Log.LogError(e);
            }
        }
    }

    public static Type[] GetAllAvailableListeners() =>
        listeners.Keys.Where(l => !typeof(LogicListener).IsAssignableFrom(l)).ToArray();

    public static void Listen<T>(Action method) where T : BaseListener
    {
        Listen(typeof(T), method);
    }

    public static void Listen(Type type, Action method)
    {
        if (!listeners.TryGetValue(type, out BaseListener listener))
            throw new ArgumentException($"{type} is not a available listener type.");
        listener.Listen(method);
    }

    public void Listen(Action method)
    {
        lock (_lock)
        {
            if (GetActive())
            {
                method?.Invoke();
                return;
            }

            OnActivated += method;
        }
    }

    protected abstract void Patch(Harmony harmony, Action<bool> setActive);

    protected virtual int GetPatchPriority() => Priority.Normal;

    static BaseListener()
    {
        List<Type> types = Assembly.GetExecutingAssembly().GetTypes()
            .Where(t => typeof(BaseListener).IsAssignableFrom(t) && !t.IsAbstract).ToList();
        foreach (Type type in types)
        {
            BaseListener listener = (BaseListener)Activator.CreateInstance(type)!;
            listeners.Add(type, listener);
        }
    }

    private void SetActive(bool active)
    {
        lock (_lock)
        {
            if (active)
            {
                Plugin.Instance.Log.LogInfo(_isActivated ? $"{GetType().Name}被重复激活" : $"{GetType().Name}被激活");
            }

            _isActivated = active;
            if (active)
            {
                OnActivated?.Invoke();
                OnActivated = null;
            }
        }
    }

    private bool GetActive() => _isActivated;
}