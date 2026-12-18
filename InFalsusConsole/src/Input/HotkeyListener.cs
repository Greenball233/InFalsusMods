using ifapp.Game.Input;
using UnityEngine.InputSystem;

namespace InFalsusConsole.Input;

/// <summary>
///     hotkey logic. The actual dispatch hook lives in <see cref="InputHarmony" />.
/// </summary>
internal static class HotkeyListener
{
    private static Dictionary<Key, Action> _dictionary = new();

    // Kept for behaviour parity with the old native detour: the input manager can
    // deliver the same key-down event to more than one receiver, so the toggle is
    // only applied to the first delivery.
    private static bool bounce;

    internal static bool TryConsume(InputEvent inputEvent, ref bool eventConsumed)
    {
        if (inputEvent.EventType != InputEventType.KeyboardKey ||
            !inputEvent.IsPressedValue)
        {
            return false;
        }

        bool matched = false;
        Action act = null;
        foreach (KeyValuePair<Key, Action> pair in _dictionary)
        {
            if (inputEvent.KeyCodeValue != pair.Key) continue;
            matched = true;
            act = pair.Value;
            break;
        }

        if (!matched) return false;

        bounce = !bounce;
        if (!bounce)
        {
            return true;
        }

        act?.Invoke();
        eventConsumed = true;
        return true;
    }

    public static bool Register(Key key, Action action)
    {
        return _dictionary.TryAdd(key, action);
    }

    public static bool Unregister(Key key)
    {
        return _dictionary.Remove(key);
    }
}