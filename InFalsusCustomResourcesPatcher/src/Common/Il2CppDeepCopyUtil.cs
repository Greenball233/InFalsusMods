using System.Reflection;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Object = UnityEngine.Object;

namespace InFalsusCustomResourcesPatcher.Common;

/// <summary>
/// IL2CPP ScriptableObject / MonoBehaviour 的通用递归深拷贝。
///
/// 只遍历目标类型自己声明的 public 实例属性（即 interop 暴露的原生字段），
/// 跳过 UnityEngine.Object 的 name / hideFlags 等基础属性。
///
/// 规则：
/// - Material：复制 Material，并递归复制它引用的 Texture2D；
/// - ScriptableObject：复制后继续递归 CopyFields；
/// - 其它 Unity Object：Object.Instantiate；
/// - Il2CppReferenceArray / Il2CppStructArray / System.Array：新建数组并递归复制元素；
/// - Il2Cpp List：新建 List 并递归复制元素；
/// - 其它值类型 / string / enum：直接赋值。
///
/// 同一个源对象在本次拷贝中只会复制一次：共享的 Texture / Material 会复用同一个副本。
/// </summary>
public static class Il2CppDeepCopyUtil
{
    private static readonly List<Object> KeepAlive = new();
    private static readonly HashSet<Type> WarnedTypes = new();

    private static void WarnUnhandled(Type type, string reason)
    {
        if (type == null || !WarnedTypes.Add(type))
            return;

        Plugin.Instance?.Log.LogWarning(
            $"[DeepCopy] 未明确处理的类型 {type.FullName}: {reason}，将保留原引用/浅拷贝");
    }

    public static void CopyFields(object source, object target)
    {
        CopyFields(
            source,
            target,
            new Dictionary<object, object>(ReferenceEqualityComparer.Instance),
            new HashSet<object>(ReferenceEqualityComparer.Instance));
    }

    public static object CloneValue(object value)
    {
        return CloneValue(
            value,
            new Dictionary<object, object>(ReferenceEqualityComparer.Instance),
            new HashSet<object>(ReferenceEqualityComparer.Instance));
    }

    private static void CopyFields(
        object source,
        object target,
        Dictionary<object, object> clones,
        HashSet<object> inProgress)
    {
        if (source == null || target == null)
            return;

        Type type = source.GetType();
        foreach (PropertyInfo property in type.GetProperties(
                     BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.DeclaringType == typeof(Object) ||
                !property.CanRead ||
                !property.CanWrite ||
                property.GetIndexParameters().Length != 0)
            {
                continue;
            }

            object value = property.GetValue(source);
            object copy = CloneValue(value, clones, inProgress);
            property.SetValue(target, copy);
        }
    }

    private static object CloneValue(
        object value,
        Dictionary<object, object> clones,
        HashSet<object> inProgress)
    {
        if (value == null)
            return null;

        if (value.GetType().IsValueType || value is string)
            return value;

        if (clones.TryGetValue(value, out object existing))
            return existing;

        // 循环引用：先返回原对象，避免无限递归。
        if (!inProgress.Add(value))
            return value;

        try
        {
            object copy = value switch
            {
                Object unityObject => CloneUnityObject(unityObject, clones, inProgress),
                _ => CloneNonUnity(value, clones, inProgress)
            };

            clones[value] = copy;
            return copy;
        }
        finally
        {
            inProgress.Remove(value);
        }
    }

    private static object CloneNonUnity(
        object value,
        Dictionary<object, object> clones,
        HashSet<object> inProgress)
    {
        Type type = value.GetType();

        if (type.IsGenericType)
        {
            Type definition = type.GetGenericTypeDefinition();
            if (definition == typeof(Il2CppReferenceArray<>) ||
                definition == typeof(Il2CppStructArray<>))
            {
                return CloneIl2CppArray(value, type, clones, inProgress);
            }

            if (definition == typeof(Il2CppSystem.Collections.Generic.List<>))
                return CloneIl2CppList(value, type, clones, inProgress);
        }

        if (type.IsArray)
            return CloneSystemArray((Array)value, clones, inProgress);

        WarnUnhandled(type, "非 Unity 对象");
        return value;
    }

    private static object CloneIl2CppArray(
        object source,
        Type type,
        Dictionary<object, object> clones,
        HashSet<object> inProgress)
    {
        Type elementType = type.GetGenericArguments()[0];
        PropertyInfo lengthProperty = type.GetProperty("Length");
        PropertyInfo item = type.GetProperty("Item");

        if (lengthProperty == null || item == null)
        {
            WarnUnhandled(type, "IL2CPP 数组缺少 Length/Item");
            return source;
        }

        int length = (int)lengthProperty.GetValue(source)!;
        object copy = Activator.CreateInstance(type, length)!;
        clones[source] = copy;

        for (int i = 0; i < length; i++)
        {
            object value = item.GetValue(source, new object[] { i });
            item.SetValue(copy, CloneValue(value, clones, inProgress), new object[] { i });
        }

        return copy;
    }

    private static object CloneIl2CppList(
        object source,
        Type type,
        Dictionary<object, object> clones,
        HashSet<object> inProgress)
    {
        Type elementType = type.GetGenericArguments()[0];
        PropertyInfo countProperty = type.GetProperty("Count");
        MethodInfo add = type.GetMethod("Add", new[] { elementType });
        PropertyInfo item = type.GetProperty("Item");

        if (countProperty == null || add == null || item == null)
        {
            WarnUnhandled(type, "IL2CPP List 缺少 Count/Add/Item");
            return source;
        }

        int count = (int)countProperty.GetValue(source)!;
        object copy = Activator.CreateInstance(type)!;
        clones[source] = copy;

        for (int i = 0; i < count; i++)
        {
            object value = item.GetValue(source, new object[] { i });
            add.Invoke(copy, new[] { CloneValue(value, clones, inProgress) });
        }

        return copy;
    }

    private static Array CloneSystemArray(
        Array source,
        Dictionary<object, object> clones,
        HashSet<object> inProgress)
    {
        Type elementType = source.GetType().GetElementType()!;
        Array copy = Array.CreateInstance(elementType, source.Length);
        clones[source] = copy;

        for (int i = 0; i < source.Length; i++)
            copy.SetValue(CloneValue(source.GetValue(i), clones, inProgress), i);

        return copy;
    }

    private static Object CloneUnityObject(
        Object source,
        Dictionary<object, object> clones,
        HashSet<object> inProgress)
    {
        string sourceTypeName = source.GetType().Name;

        // AudioClip 来自 bundle，必须复制并 KeepAlive，否则 bundle 卸载后会被销毁。
        if (sourceTypeName == "AudioClip")
        {
            Object clipCopy = Object.Instantiate(source);
            KeepAlive.Add(clipCopy);
            clones[source] = clipCopy;
            return clipCopy;
        }

        // AudioSource / AudioListener 不复制，避免制造额外播放源。
        if (sourceTypeName is "AudioSource" or "AudioListener")
            return source;

        bool knownType =
            source is Material ||
            source is GameObject ||
            source is Component ||
            source is ScriptableObject ||
            source is Texture ||
            source is Sprite ||
            sourceTypeName is "Mesh"
                or "AnimationClip"
                or "VideoClip"
                or "RuntimeAnimatorController"
                or "TextAsset"
                or "Font";

        if (!knownType)
        {
            WarnUnhandled(source.GetType(), "Unity Object 未明确分类");
            return source;
        }

        Object copy = Object.Instantiate(source);
        KeepAlive.Add(copy);
        clones[source] = copy;

        if (source is Material material)
        {
            Material materialCopy = (Material)copy;

            foreach (string propertyName in material.GetPropertyNames(MaterialPropertyType.Texture))
            {
                Texture texture = material.GetTexture(propertyName);
                if (texture == null)
                    continue;

                Texture textureCopy = (Texture)CloneValue(texture, clones, inProgress);
                materialCopy.SetTexture(propertyName, textureCopy);
            }

            return copy;
        }

        if (source is GameObject gameObject)
        {
            // Instantiate 已经复制了 Transform / 子物体 / Component；
            // 这里检查克隆出来的每个 Component 上引用到的 Material / Texture / ScriptableObject。
            DeepCopyComponentAssets(copy, clones, inProgress);
            return copy;
        }

        if (source is Component)
        {
            DeepCopyComponentAssets(copy, clones, inProgress);
            return copy;
        }

        // 嵌套 ScriptableObject 继续递归。
        if (source is ScriptableObject)
            CopyFields(source, copy, clones, inProgress);

        return copy;
    }

    /// <summary>
    /// GameObject.Instantiate 只复制组件本身，组件上的 Material / Texture 引用仍然指向原资源。
    /// 这里遍历克隆出来的整棵 GameObject 层级，只处理资源引用类型的属性。
    /// </summary>
    private static void DeepCopyComponentAssets(
        Object copyObject,
        Dictionary<object, object> clones,
        HashSet<object> inProgress)
    {
        GameObject root = copyObject as GameObject;
        if (root == null && copyObject is Component component)
            root = component.gameObject;

        if (root == null)
            return;

        foreach (Component componentInClone in root.GetComponentsInChildren<Component>(true))
        {
            Type type = componentInClone.GetType();

            foreach (PropertyInfo property in type.GetProperties(
                         BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.DeclaringType == typeof(Object) ||
                    !property.CanRead ||
                    !property.CanWrite ||
                    property.GetIndexParameters().Length != 0)
                {
                    continue;
                }

                if (!IsAssetReferenceType(property.PropertyType))
                    continue;

                object value = property.GetValue(componentInClone);
                property.SetValue(
                    componentInClone,
                    CloneValue(value, clones, inProgress));
            }
        }
    }

    private static bool IsAssetReferenceType(Type type)
    {
        if (type.IsArray)
            return IsAssetReferenceType(type.GetElementType()!);

        if (type.IsGenericType)
        {
            Type definition = type.GetGenericTypeDefinition();
            if (definition == typeof(Il2CppReferenceArray<>) ||
                definition == typeof(Il2CppStructArray<>) ||
                definition == typeof(Il2CppSystem.Collections.Generic.List<>))
            {
                return IsAssetReferenceType(type.GetGenericArguments()[0]);
            }
        }

        // 这里只列“引用式资源”。Transform / GameObject / Component 这种场景引用
        // 不应该被复制，Instantiate 已经处理过。
        return type.Name is "AudioClip"
                   or "VideoClip"
                   or "AnimationClip"
                   or "RuntimeAnimatorController"
                   or "TextAsset"
                   or "Mesh"
                   or "Font"
                   or "Shader" ||
               typeof(Material).IsAssignableFrom(type) ||
               typeof(Texture).IsAssignableFrom(type) ||
               typeof(Sprite).IsAssignableFrom(type) ||
               typeof(ScriptableObject).IsAssignableFrom(type);
    }
}
