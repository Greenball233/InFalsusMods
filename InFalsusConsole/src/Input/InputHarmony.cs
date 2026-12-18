using System.Reflection;
using HarmonyLib;
using HarmonyLib.Public.Patching;
using ifapp.Game.Input;
using InputManager = ifapp.Game.Input.InputManager;

namespace InFalsusConsole.Input;

/// <summary>
///     Single Harmony owner of <see cref="InputManager.ProcessEventOnInputReceiver" />.
///     F1 is handled here.
/// </summary>
internal static class InputHarmony
{
    private const string HarmonyId = "com.greenball233.console.input";

    private static readonly HashSet<string> KnownPatchers = new()
    {
        HarmonyId,
        "com.greenball233.infalsus.lagrangescore.input"
    };

    private static readonly MethodInfo Target = typeof(InputManager).GetMethod(
        nameof(InputManager.ProcessEventOnInputReceiver),
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    private static Harmony _harmony;
    private static InputEventHarmonyPatcher _patcher;
    private static bool _installed;

    /// <summary>
    ///     Installs the custom IL2CPP Harmony patcher and the F1 prefix.
    /// </summary>
    internal static void Install()
    {
        if (_installed)
        {
            return;
        }

        _installed = true;

        try
        {
            if (Target == null)
            {
                Fail("InputManager.ProcessEventOnInputReceiver was not found.");
                return;
            }

            _patcher = new InputEventHarmonyPatcher(Target);
            if (!_patcher.IsValid)
            {
                throw new InvalidOperationException(
                    "The custom IL2CPP Harmony patcher could not be created.");
            }

            // HarmonySupport registers its resolver during BepInEx startup. Registering ours
            // afterwards lets us override the resolver for this one method only.
            PatchManager.ResolvePatcher += ResolvePatcher;

            Patches patchInfo = Harmony.GetPatchInfo(Target);

            bool hasOtherPatches = patchInfo != null && patchInfo.Owners.Count > 0;

            if (hasOtherPatches)
            {
                HashSet<string> set = patchInfo.Owners.ToHashSet();
                set.ExceptWith(KnownPatchers);
                if (set.Count != 0)
                {
                    Fail("Another Harmony patcher resolver claimed the input method.");
                    return;
                }

                foreach (string patcher in KnownPatchers)
                {
                    Harmony.UnpatchID(patcher);
                }
            }

            _harmony = new Harmony(HarmonyId);
            _harmony.Patch(Target,
                prefix: new HarmonyMethod(typeof(InputHarmony), nameof(Prefix)));

            Plugin.Logger?.LogInfo("InputManager.ProcessEventOnInputReceiver is now patched by Harmony.");
        }
        catch (Exception ex)
        {
            Plugin.Logger?.LogError("Input Harmony installation failed: " + ex);
            try
            {
                _harmony?.Unpatch(Target, HarmonyPatchType.All, HarmonyId);
            }
            catch
            {
                // Best effort only.
            }

            Fail("Input Harmony installation threw an exception.");
        }
    }

    private static void ResolvePatcher(object sender, PatchManager.PatcherResolverEventArgs args)
    {
        if (_patcher is { IsValid: true } &&
            args.Original.DeclaringType == Target.DeclaringType &&
            args.Original.Name == Target.Name)
        {
            args.MethodPatcher = _patcher;
        }
    }

    [HarmonyPrefix]
    private static bool Prefix(ref InputEvent inputEvent, ref bool eventConsumed)
    {
        try
        {
            if (HotkeyListener.TryConsume(inputEvent, ref eventConsumed))
            {
                return false;
            }
        }
        catch (Exception ex)
        {
            Plugin.Logger?.LogWarning("LagrangeScore F1 handling failed: " + ex);
        }

        return true;
    }

    private static void Fail(string reason)
    {
        Plugin.Logger?.LogError("Input Harmony takeover aborted: " + reason);
    }
}