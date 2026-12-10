using System.IO;
using Il2CppInterop.Runtime.InteropTypes;
using UnityEngine.AddressableAssets;
using UnityEngine.AddressableAssets.ResourceLocators;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.SceneManagement;

namespace InFalsusCustomResourcesPatcher.Scenes;

/// <summary>
/// 从 Addressables 目录里列出场景名。
/// 游戏的场景在 asset bundle 里，SceneManager 的 build settings 通常不完整。
/// </summary>
public static class SceneCatalog
{
    private static bool _warned;

    public static List<string> GetAllSceneNames()
        => TryGetAllSceneNames(out List<string> names) ? names : new List<string>();

    public static bool TryGetAllSceneNames(out List<string> names)
    {
        try
        {
            names = GetAllSceneNamesCore();
            return true;
        }
        catch (Exception e)
        {
            names = new List<string>();

            if (!_warned)
            {
                _warned = true;
                Plugin.Instance?.Log.LogWarning(
                    "Addressables locations are still being modified; scene list is unavailable right now. " +
                    e.Message);
            }

            return false;
        }
    }

    private static List<string> GetAllSceneNamesCore()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var locators = Addressables.ResourceLocators;
        if (locators != null)
        {
            var locatorEnumerator = locators.GetEnumerator()
                .Cast<Il2CppSystem.Collections.IEnumerator>();
            while (locatorEnumerator.MoveNext())
            {
                IResourceLocator locator = locatorEnumerator.Current.Cast<IResourceLocator>();
                if (locator == null)
                    continue;

                var locations = locator.AllLocations;
                if (locations == null)
                    continue;

                var locationEnumerator = locations.GetEnumerator()
                    .Cast<Il2CppSystem.Collections.IEnumerator>();
                while (locationEnumerator.MoveNext())
                {
                    IResourceLocation location = locationEnumerator.Current.Cast<IResourceLocation>();
                    if (location == null || !IsSceneLocation(location))
                        continue;

                    string path = location.PrimaryKey;
                    if (string.IsNullOrEmpty(path) ||
                        !path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
                    {
                        path = location.InternalId;
                    }

                    if (string.IsNullOrEmpty(path))
                        continue;

                    string name = Path.GetFileNameWithoutExtension(path);
                    if (!string.IsNullOrEmpty(name))
                        names.Add(name);
                }
            }
        }

        // 有些 build 可能把场景放在 build settings 里，补一下。
        int buildSceneCount = SceneManager.sceneCountInBuildSettings;
        for (int i = 0; i < buildSceneCount; i++)
        {
            names.Add(Path.GetFileNameWithoutExtension(SceneUtility.GetScenePathByBuildIndex(i)));
        }

        return names.OrderBy(n => n, StringComparer.Ordinal).ToList();
    }

    private static bool IsSceneLocation(IResourceLocation location)
    {
        string typeName = location.ResourceType?.Name;
        if (typeName == nameof(Scene) ||
            typeName == nameof(UnityEngine.ResourceManagement.ResourceProviders.SceneInstance))
            return true;

        string primaryKey = location.PrimaryKey;
        return !string.IsNullOrEmpty(primaryKey) &&
               primaryKey.EndsWith(".unity", StringComparison.OrdinalIgnoreCase);
    }
}
