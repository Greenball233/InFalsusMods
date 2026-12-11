extern alias GameAssembly;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using BepInEx;
using HarmonyLib;
using ifapp.Game.Data;
using ifapp.Game.UI.Common;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Runtime;
using InFalsusCustomResourcesPatcher.Data.Utils;
using Str;
using UnityEngine;
using CardInventoryLayer = GameAssembly::ifapp.Game.Scenes.Recipe.CardInventoryLayer;
using FastTextControl = global::FastText.FastText;

namespace InFalsusQoL.Features;

/// <summary>
/// 卡牌删除二次确认弹窗：在正文后追加“此卡被哪些 Encounter 配队依赖”。
///
/// 游戏流程：
///   CardInventoryLayer._oT() 检查选中卡 -> 显示 UiModal -> 确认时 CardInventoryLayer._VT()
/// 其中“最后一张不能删”会走另一个提示弹窗，本补丁只在普通删除确认弹窗上追加信息。
/// </summary>
internal static class CardDeletionDependencyPatch
{
    /// <summary>普通删除确认弹窗的正文文本 Key（见 CardInventoryLayer._oT 的调用）。</summary>
    private const int CardDeletionConfirmBodyKey = 161;

    /// <summary>SavedDeck.CardIds 固定缓冲区的槽位数。</summary>
    private const int DeckCardSlotCount = 5;

    /// <summary>单张卡最多列出多少个 Encounter，避免弹窗无限变长。</summary>
    private const int MaxEncountersPerCard = 20;

    /// <summary>UiModal._vtA(TextParameters, TextParameters, ...) 的 IL2CPP 方法 token。</summary>
    private const int UiModalVtAToken = 100663710;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void UiModalVtADelegate(
        IntPtr self,
        IntPtr title,
        IntPtr body,
        int a4,
        int a5,
        int a6,
        int a7,
        IntPtr a8,
        IntPtr a9,
        int a10,
        IntPtr methodInfo);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int DobbyHookDelegate(IntPtr address, IntPtr replaceFunc, out IntPtr originFunc);

    private static IntPtr _dobbyHandle;
    private static IntPtr _vtAAddress;
    private static UiModalVtADelegate _vtAOriginal;
    private static UiModalVtADelegate _vtAHook;

    // 不硬编码 TextParameters.Key 的偏移，启动时从 IL2CPP metadata 查。
    private static int _textParametersKeyOffset = -1;

    // SavedDeck 的原生布局。
    //
    // 注意：不能用 Il2CppStructArray<SavedDeck> 的索引器/AsSpan() 读！
    // 运行时（.NET 6 CoreCLR）Unsafe.SizeOf<SavedDeck>() 是 21，
    // 而 IL2CPP 数组的元素步长是 24。用索引器会让所有 deck 都错位。
    // 这里改为：原生元素步长 + metadata 字段偏移，直接读数组内存。
    private static int _savedDeckStride = -1;
    private static int _savedDeckCardIdsOffset = -1;
    private static int _savedDeckAssignedOffset = -1;

    // 删除确认弹窗 subtext 使用的固定字号。
    private const float SubTextFontSize = 4f;

    // 诊断：抓取 _YtA 之后若干帧的最终渲染状态。
    private static IntPtr _diagModal;
    private static int _diagFrames;
    private static int _calculatedOffset = -1;

    public static void Init(Harmony harmony)
    {
        try
        {
            harmony.PatchAll(typeof(CardDeletionDependencyPatch));
        }
        catch (Exception e)
        {
            // 这个功能是可选增强，补丁失败不应该拖垮整个插件。
            Plugin.Instance?.Log.LogWarning("卡牌删除依赖提示补丁加载失败: " + e);
            return;
        }

        InstallUiModalVtANativeHook();
        ResolveSavedDeckLayout();
        LogConstrained2DLayout();
        Plugin.Instance?.Log.LogInfo("卡牌删除确认：Encounter 依赖提示已启用");
    }

    /// <summary>
    /// 用 native detour 直接 hook UiModal._vtA(...)。
    ///
    /// 这里特意不 hook FastText.SetText：那个方法每帧/每次文本更新都会调用，
    /// 会给选曲等界面带来明显的 managed 回调开销。
    /// _vtA 只在弹窗创建时调用，频率低得多。
    ///
    /// native 签名：
    ///   void UiModal__vtA(UiModal* self, TextParameters* title, TextParameters* body,
    ///                     int, int, int, int, Action*, Action*, bool, MethodInfo*)
    /// TextParameters 的第 0 个 int 就是 Key。
    /// </summary>
    private static void InstallUiModalVtANativeHook()
    {
        try
        {
            _textParametersKeyOffset = ResolveTextParametersKeyOffset();

            IntPtr clazz = IL2CPP.GetIl2CppClass("Game.UI.Common.dll", "ifapp.Game.UI.Common", "UiModal");
            if (clazz == IntPtr.Zero)
            {
                Plugin.Instance?.Log.LogWarning("[QoL] 找不到 UiModal 类，native hook 未安装");
                return;
            }

            IntPtr methodInfo = IL2CPP.GetIl2CppMethodByToken(clazz, UiModalVtAToken);
            if (methodInfo == IntPtr.Zero)
            {
                Plugin.Instance?.Log.LogWarning("[QoL] 找不到 UiModal._vtA 方法，native hook 未安装");
                return;
            }

            IntPtr native = Marshal.ReadIntPtr(methodInfo);
            if (native == IntPtr.Zero)
            {
                Plugin.Instance?.Log.LogWarning("[QoL] UiModal._vtA 地址为空，native hook 未安装");
                return;
            }

            _vtAHook = VtAHook;
            IntPtr hook = Marshal.GetFunctionPointerForDelegate(_vtAHook);

            string dobbyPath = Path.Combine(Paths.BepInExRootPath, "core", "dobby.dll");
            _dobbyHandle = NativeLibrary.Load(dobbyPath);
            IntPtr dobbyHookPtr = NativeLibrary.GetExport(_dobbyHandle, "DobbyHook");
            var dobbyHook =
                Marshal.GetDelegateForFunctionPointer<DobbyHookDelegate>(dobbyHookPtr);

            int result = dobbyHook(native, hook, out IntPtr original);
            if (result != 0)
            {
                Plugin.Instance?.Log.LogWarning(
                    $"[QoL] DobbyHook 失败: result={result}, target=0x{native:X}");
                return;
            }

            _vtAAddress = native;
            _vtAOriginal = Marshal.GetDelegateForFunctionPointer<UiModalVtADelegate>(original);

            Plugin.Instance?.Log.LogInfo(
                $"[QoL] UiModal._vtA native hook installed: target=0x{native:X}, hook=0x{hook:X}, original=0x{original:X}");
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogWarning("[QoL] UiModal._vtA native hook 安装失败: " + e);
        }
    }

    private static int ResolveTextParametersKeyOffset()
    {
        try
        {
            IntPtr clazz = IL2CPP.GetIl2CppClass("Str.dll", "Str", "TextParameters");
            if (clazz == IntPtr.Zero)
                return -1;

            IntPtr field = IL2CPP.GetIl2CppField(clazz, "Key");
            if (field == IntPtr.Zero)
                return -1;

            int metadataOffset = (int)IL2CPP.il2cpp_field_get_offset(field);

            // IL2CPP 的 field offset 是相对 boxed object 的（前面有 klass + monitor）。
            // 我们拿到的是 raw struct pointer（TextParameters*），要减掉对象头。
            int objectHeader = IntPtr.Size * 2;
            int rawOffset = metadataOffset >= objectHeader
                ? metadataOffset - objectHeader
                : metadataOffset;

            Plugin.Instance?.Log.LogInfo(
                $"[QoL] TextParameters.Key metadataOffset=0x{metadataOffset:X}, " +
                $"rawOffset=0x{rawOffset:X}");

            return rawOffset;
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogWarning(
                "[QoL] 查询 TextParameters.Key 偏移失败: " + e.Message);
            return -1;
        }
    }

    /// <summary>
    /// 查询 SavedDeck 的原生布局：
    /// 数组元素步长、CardIds 的 raw 偏移、Assigned 的 raw 偏移。
    /// </summary>
    private static void ResolveSavedDeckLayout()
    {
        if (_savedDeckStride > 0)
            return;

        try
        {
            IntPtr clazz = IL2CPP.GetIl2CppClass(
                "Game.Data.dll", "ifapp.Game.Data", "SavedDeck");
            if (clazz == IntPtr.Zero)
            {
                Plugin.Instance?.Log.LogWarning("[QoL] 找不到 SavedDeck 类");
                return;
            }

            int stride = IL2CPP.il2cpp_class_array_element_size(clazz);
            IntPtr cardIdsField = IL2CPP.GetIl2CppField(clazz, "CardIds");
            IntPtr assignedField = IL2CPP.GetIl2CppField(clazz, "Assigned");
            if (stride <= 0 || cardIdsField == IntPtr.Zero || assignedField == IntPtr.Zero)
            {
                Plugin.Instance?.Log.LogWarning("[QoL] SavedDeck 字段查询失败");
                return;
            }

            // metadata 偏移基于 boxed object，raw struct 要去掉对象头。
            int objectHeader = IntPtr.Size * 2;
            int cardIdsOffset = (int)IL2CPP.il2cpp_field_get_offset(cardIdsField) - objectHeader;
            int assignedOffset = (int)IL2CPP.il2cpp_field_get_offset(assignedField) - objectHeader;

            _savedDeckStride = stride;
            _savedDeckCardIdsOffset = cardIdsOffset;
            _savedDeckAssignedOffset = assignedOffset;

            Plugin.Instance?.Log.LogInfo(
                $"[QoL] SavedDeck stride={stride}, " +
                $"CardIds+=0x{cardIdsOffset:X}, Assigned+=0x{assignedOffset:X}");
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogWarning("[QoL] 查询 SavedDeck 布局失败: " + e.Message);
        }
    }

    /// <summary>il2cpp 数组元素数据起点：klass + monitor + bounds + max_length。</summary>
    private static IntPtr GetArrayDataStart(IntPtr array)
        => IntPtr.Add(array, IntPtr.Size * 4);

    private static int ReadDeckCardId(IntPtr data, int deckIndex, int slot)
        => Marshal.ReadInt32(
            data,
            deckIndex * _savedDeckStride + _savedDeckCardIdsOffset + slot * sizeof(int));

    private static bool IsDeckAssigned(IntPtr data, int deckIndex)
        => Marshal.ReadByte(data, deckIndex * _savedDeckStride + _savedDeckAssignedOffset) != 0;

    /// <summary>
    /// 诊断：解析 Constrained2D.Calculated(_m._ti) 的字段偏移。
    /// </summary>
    private static void LogConstrained2DLayout()
    {
        try
        {
            IntPtr c2d = IL2CPP.GetIl2CppClass(
                "Game.UI.Common.dll", "ifapp.Game.UI.Common", "Constrained2D");
            IntPtr calcField = c2d != IntPtr.Zero
                ? IL2CPP.GetIl2CppField(c2d, "Calculated")
                : IntPtr.Zero;
            IntPtr ti = IL2CPP.GetIl2CppClass("Game.UI.Common.dll", "_m", "_ti");
            if (c2d == IntPtr.Zero || calcField == IntPtr.Zero || ti == IntPtr.Zero)
            {
                Plugin.Instance?.Log.LogWarning("[QoL][diag] 无法解析 Constrained2D 布局");
                return;
            }

            int header = IntPtr.Size * 2;
            int calcOffset = (int)IL2CPP.il2cpp_field_get_offset(calcField) - header;
            _calculatedOffset = calcOffset;

            var sb = new StringBuilder();
            sb.Append($"[QoL][diag] Constrained2D.Calculated raw+0x{calcOffset:X}");

            foreach (string name in new[]
                     {
                         "_qHb", "_QHb", "_rHb", "_RHb", "_sHb",
                         "_uHb", "_UHb", "_vHb", "_wHb"
                     })
            {
                IntPtr field = IL2CPP.GetIl2CppField(ti, name);
                if (field == IntPtr.Zero)
                {
                    sb.Append(' ').Append(name).Append("=?");
                    continue;
                }

                int raw = (int)IL2CPP.il2cpp_field_get_offset(field) - header;
                sb.Append(' ').Append(name).Append("=+0x").Append(raw.ToString("X"));
            }

            Plugin.Instance?.Log.LogInfo(sb.ToString());
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogWarning("[QoL][diag] Constrained2D 布局解析失败: " + e.Message);
        }
    }

    private static void VtAHook(
        IntPtr self,
        IntPtr title,
        IntPtr body,
        int a4,
        int a5,
        int a6,
        int a7,
        IntPtr a8,
        IntPtr a9,
        int a10,
        IntPtr methodInfo)
    {
        // 绝大多数弹窗都没有 pending，先读一次 bool，避免无谓地读 body/Key。
        bool pending = CardDeletionDependencyContext.HasPending;

        // 删除确认的正文 Key 是 Strings.Key.Empty(161)。
        // _vtA 只有在 bodyKey != 161 时才会走“显示 subtext 容器”的分支。
        // 这里在调用原方法前临时把 Key 换成 FreePlay(162)，骗过这个判断；
        // 原方法返回后恢复（modal 内部已经拷贝了 162）。
        int keyOffset = _textParametersKeyOffset >= 0 ? _textParametersKeyOffset : 0;
        IntPtr keyAddress = body != IntPtr.Zero ? IntPtr.Add(body, keyOffset) : IntPtr.Zero;

        bool spoofBodyKey = pending &&
                            keyAddress != IntPtr.Zero &&
                            Marshal.ReadInt32(keyAddress) == CardDeletionConfirmBodyKey;

        if (spoofBodyKey)
            Marshal.WriteInt32(keyAddress, (int)Strings.Key.FreePlay);

        _vtAOriginal(self, title, body, a4, a5, a6, a7, a8, a9, a10, methodInfo);

        if (spoofBodyKey)
            Marshal.WriteInt32(keyAddress, CardDeletionConfirmBodyKey);

        if (!spoofBodyKey || self == IntPtr.Zero)
            return;

        try
        {
            if (!CardDeletionDependencyContext.TryGetSuffix(out string suffix))
                return;

            var modal = Il2CppObjectPool.Get<UiModal>(self);
            if (modal == null)
                return;

            // 正文已经被换成 Key 162 并走完显示流程，直接取 subtext 即可。
            FastTextControl text = modal.topHalfSubText;
            if (text == null)
                text = modal.topHalfText;

            if (text == null)
            {
                Plugin.Instance?.Log.LogWarning(
                    "[QoL] UiModal 上没有可用的正文 FastText");
                return;
            }

            // 真实正文 Key 161 是 Strings.Key.Empty。
            // 不要读 text.GetText()：为了显示 subtext，我们临时把 bodyKey
            // 换成了 FreePlay(162)，此时 GetText() 会是 "Unlinked"/"Free Play"，
            // 不能把它拼进最终正文。
            // 游戏的删除确认弹窗正文 Key 161 是 Strings.Key.Empty，
            // _vtA 里只有 bodyKey != 161 时才会去动画/显示 subtext 容器。
            // 所以写文本前先手动激活 topHalfSubTextC2d 和 FastText。
            EnsureSubTextVisible(modal, text, modal.topHalfText);

            // 正文只写依赖信息。
            string finalText = suffix.TrimStart('\r', '\n');

            text.SetTextNonLocalized(finalText);
            modal._YtA();

            LogSubTextState(modal, text, finalText.Length, "after layout");
            _diagModal = self;
            _diagFrames = 30;
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogWarning("追加 Encounter 依赖信息失败: " + e);
        }
    }

    /// <summary>只读诊断：把布局后的 visible 状态打印出来，便于定位“字看不见”。</summary>
    private static void LogSubTextState(
        UiModal modal,
        FastTextControl text,
        int finalLength,
        string tag)
    {
        Constrained2D container = modal.topHalfSubTextC2d;
        string containerState = container == null
            ? "null"
            : $"active={container.gameObject.activeInHierarchy}, enabled={container.enabled}, " +
              $"scale={container.transform.localScale}, pos={container.transform.position}";

        string rawState = string.Empty;
        if (container != null && _calculatedOffset >= 0)
        {
            IntPtr p = container.Pointer;
            var sb = new StringBuilder();
            sb.Append(" raw[");
            foreach (int off in new[]
                     {
                         200, 204, 224, 228, 232, 252, 256, 260, 264,
                         268, 272, 276, 280, 284, 288, 292, 296
                     })
            {
                sb.Append(off).Append('=')
                    .Append(BitConverter.Int32BitsToSingle(Marshal.ReadInt32(p, off))
                        .ToString("0.###")).Append(' ');
            }

            sb.Append(']');
            rawState = sb.ToString();
        }

        Plugin.Instance?.Log.LogInfo(
            $"[QoL] subtext {tag}: fontSize={text.FontSize:F1}, " +
            $"alpha={text.topColor.a:F2}, maxVisible={text.maxVisibleCharacters}, " +
            $"c2dScale={text.calculatedC2DScale}, textLength={text.GetText()?.Length ?? -1}/{finalLength}, " +
            $"textActive={text.gameObject.activeInHierarchy}, textEnabled={text.enabled}, " +
            $"textScale={text.transform.localScale}, textPos={text.transform.position}, " +
            $"rawBounds={DescribeBounds(text)}, lastLine={text.lastLineCount}, " +
            $"{DescribeRenderer(text)}container[{containerState}]{rawState}");
    }

    private static string DescribeBounds(FastTextControl text)
    {
        try
        {
            IntPtr p = text.Pointer;
            float x = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(p, 0xF4));
            float y = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(p, 0xF8));
            float z = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(p, 0xFC));
            float w = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(p, 0x100));
            return $"({x:0.##},{y:0.##},{z:0.##},{w:0.##})";
        }
        catch
        {
            return "?";
        }
    }

    private static string DescribeRenderer(FastTextControl text)
    {
        try
        {
            IntPtr rendererPtr = Marshal.ReadIntPtr(text.Pointer, 0x108);
            IntPtr filterPtr = Marshal.ReadIntPtr(text.Pointer, 0x110);

            string renderer = "null";
            if (rendererPtr != IntPtr.Zero)
            {
                MeshRenderer mr = Il2CppObjectPool.Get<MeshRenderer>(rendererPtr);
                if (mr != null)
                {
                    Material mat = mr.sharedMaterial;
                    renderer = $"enabled={mr.enabled}, active={mr.gameObject.activeInHierarchy}, " +
                               $"mat={(mat != null ? mat.name : "null")}";
                }
            }

            string mesh = "null";
            if (filterPtr != IntPtr.Zero)
            {
                MeshFilter mf = Il2CppObjectPool.Get<MeshFilter>(filterPtr);
                Mesh m = mf?.sharedMesh;
                if (m != null)
                    mesh = $"verts={m.vertexCount}, bounds={m.bounds}";
            }

            return $"renderer[{renderer}], mesh[{mesh}], ";
        }
        catch (Exception e)
        {
            return $"renderer[err:{e.Message}], ";
        }
    }

    [HarmonyPatch(typeof(UiModal), nameof(UiModal.Update))]
    [HarmonyPostfix]
    private static void UiModalUpdatePostfix(UiModal __instance)
    {
        if (_diagFrames <= 0 || __instance == null)
            return;

        if (__instance.Pointer != _diagModal)
            return;

        if (--_diagFrames > 0)
            return;

        try
        {
            FastTextControl text = __instance.topHalfSubText;
            if (text != null)
                LogSubTextState(__instance, text, text.GetText()?.Length ?? 0, "after 30 frames");
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogWarning("[QoL][diag] 延迟日志失败: " + e.Message);
        }
    }

    /// <summary>
    /// Key 161 是 Strings.Key.Empty，正常弹窗里 subtext 是空/隐藏的。
    /// 写依赖信息前把组件激活。
    /// </summary>
    private static void EnsureSubTextVisible(
        UiModal modal,
        FastTextControl text,
        FastTextControl title)
    {
        try
        {
            ApplySubTextState(modal, text, title);
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogWarning("[QoL] 激活 subtext 失败: " + e.Message);
        }
    }

    /// <summary>
    /// 让 subtext 容器和 FastText 处于可见状态。
    /// _vtA 在 bodyKey == Empty(161) 时不会显示 subtext，这里手动补上。
    /// </summary>
    private static void ApplySubTextState(
        UiModal modal,
        FastTextControl text,
        FastTextControl title)
    {
        Constrained2D container = modal.topHalfSubTextC2d;
        if (container != null)
        {
            container.gameObject.SetActive(true);
            container.enabled = true;
            // 不要动 transform.localScale：第一次打开时 _YtA/Tween 会把它设成
            // C2D 使用的比例（日志里是 0.03）。强行设 1 会让后续打开的文本
            // 被放大几十倍、直接裁出屏幕。
        }

        text.gameObject.SetActive(true);
        text.enabled = true;
        text.SetMaxVisibleCharacters(int.MaxValue);

        // 颜色跟随标题，但保证 alpha 为 1。
        Color top = title != null ? title.topColor : Color.white;
        Color bottom = title != null ? title.bottomColor : Color.white;
        if (top.a <= 0.01f)
            top.a = 1f;
        if (bottom.a <= 0.01f)
            bottom.a = 1f;
        text.SetTextColor(top, bottom);

        // 固定 8：不跟随 title.FontSize，避免弹窗复用后字号漂移。
        text.SetFontSize(SubTextFontSize);

        if (text.defaultMaterial == null && title != null && title.defaultMaterial != null)
            text.SetDefaultMaterial(title.defaultMaterial, true);

        if (text.FontFamilyAsset == null && title != null && title.FontFamilyAsset != null)
            text.SetFontFamilyAsset(title.FontFamilyAsset);
    }

    [HarmonyPatch(typeof(CardInventoryLayer), nameof(CardInventoryLayer._oT))]
    [HarmonyPrefix]
    private static void CardInventoryLayerDeletePrefix(CardInventoryLayer __instance)
    {
        // _oT 内部同步构建弹窗文本，所以在这里准备好追加内容，等 TextParameters.Create 的 Postfix 消费。
        CardDeletionDependencyContext.Prepare(__instance);
    }

    [HarmonyPatch(typeof(CardInventoryLayer), nameof(CardInventoryLayer._oT))]
    [HarmonyPostfix]
    private static void CardInventoryLayerDeletePostfix()
    {
        // 没有弹窗（例如选中数量为 0）时也要清掉，避免影响下一次弹窗。
        Plugin.Instance?.Log.LogInfo(
            $"[QoL] _oT postfix pending={CardDeletionDependencyContext.HasPending}");
        CardDeletionDependencyContext.Clear();
    }

    /// <summary>
    /// 在 _oT() 与 UiModal._vtA native hook 之间传递本次删除的依赖信息。
    /// </summary>
    internal static class CardDeletionDependencyContext
    {
        private static string _suffix;

        public static void Prepare(CardInventoryLayer layer)
        {
            _suffix = null;

            try
            {
                if (TryBuildSuffix(layer, out string suffix))
                {
                    _suffix = suffix;
                    Plugin.Instance?.Log.LogInfo("卡牌删除确认：已生成 Encounter 依赖信息");
                }
            }
            catch (Exception e)
            {
                Plugin.Instance?.Log.LogWarning("生成 Encounter 依赖信息失败: " + e.Message);
            }
        }

        public static bool HasPending => !string.IsNullOrEmpty(_suffix);

        // 不消费：同一次 _oT 内游戏可能多次 SetText(Key 161)，每次都要能取到追加文本。
        // 真正的清理在 _oT Postfix 里。
        public static bool TryGetSuffix(out string suffix)
        {
            suffix = _suffix;
            return !string.IsNullOrEmpty(suffix);
        }

        public static bool TryConsume(out string suffix)
        {
            suffix = _suffix;
            _suffix = null;
            return !string.IsNullOrEmpty(suffix);
        }

        public static void Clear()
        {
            _suffix = null;
        }

        private static bool TryBuildSuffix(CardInventoryLayer layer, out string suffix)
        {
            suffix = null;

            if (layer == null || layer._gz == null || layer._gz.Count == 0)
                return false;

            CardInventory inventory;
            try
            {
                inventory = SaveUtil.GetCardInventory();
            }
            catch
            {
                return false;
            }

            if (inventory == null)
                return false;

            // 复刻 _oT 的“最后一张”判断：
            // 只要有一张选中卡是某个 CardBaseId 的最后一张，游戏会走提示弹窗而不是删除确认弹窗，
            // 这时不应该追加依赖信息。
            foreach (MediumCard medium in layer._gz)
            {
                if (medium == null)
                    continue;

                int cardBaseId = medium._gIb.CardBaseId;
                if (inventory.NumCardsOfRecipe(cardBaseId) == 1)
                    return false;
            }

            var decks = inventory.EncounterIdToSavedDeck;

            // 选中卡可能有重复（同一张卡被多个 UI 引用），按 CardId 去重。
            var selected =
                new List<(int cardId, int cardBaseId, double power, double fortitude, short[] traits)>();
            var seenCardIds = new HashSet<int>();
            foreach (MediumCard medium in layer._gz)
            {
                if (medium == null)
                    continue;

                CardInstance card = medium._gIb;
                if (card.CardId < 0 || !seenCardIds.Add(card.CardId))
                    continue;

                var traits = new List<short>();
                if (card.TraitSlotType1 != 0 && card.TraitId1 > 0)
                    traits.Add(card.TraitId1);
                if (card.TraitSlotType2 != 0 && card.TraitId2 > 0)
                    traits.Add(card.TraitId2);
                if (card.TraitSlotType3 != 0 && card.TraitId3 > 0)
                    traits.Add(card.TraitId3);

                selected.Add((
                    card.CardId,
                    card.CardBaseId,
                    card.BasePower,
                    card.BaseFortitude,
                    traits.ToArray()));
            }

            if (selected.Count == 0)
                return false;

            Strings.Localization localization = CurrentLocalization;

            var sb = new StringBuilder();
            sb.AppendLine();
            sb.AppendLine();
            sb.AppendLine(GetHeader(localization));

            foreach ((int cardId, int cardBaseId, double power, double fortitude, short[] traits) in selected)
            {
                var encounterIds = new SortedSet<int>();

                if (decks != null && _savedDeckStride > 0)
                {
                    IntPtr data = GetArrayDataStart(decks.Pointer);
                    int deckCount = decks.Length;

                    for (int encounterId = 0; encounterId < deckCount; encounterId++)
                    {
                        // 未分配的 deck 全是 -1，游戏打开手牌界面时才会从
                        // LastUsedDeckIndex 拷贝一份，不能算作依赖。
                        if (!IsDeckAssigned(data, encounterId))
                            continue;

                        for (int slot = 0; slot < DeckCardSlotCount; slot++)
                        {
                            if (ReadDeckCardId(data, encounterId, slot) == cardId)
                            {
                                encounterIds.Add(encounterId);
                                break;
                            }
                        }
                    }
                }

                sb.Append("- ");
                sb.Append(GetCardName(cardBaseId, localization));
                sb.Append(" (#");
                sb.Append(cardId);
                sb.Append(") ");
                sb.Append(FormatStat(power));
                sb.Append('/');
                sb.Append(FormatStat(fortitude));
                sb.Append(" [");
                sb.Append(traits.Length == 0
                    ? GetNoTrait(localization)
                    : string.Join(", ", traits.Select(t => "\n" + GetTraitName(t, localization))));
                sb.Append("]: ");

                if (encounterIds.Count == 0)
                {
                    sb.AppendLine(GetNone(localization));
                    continue;
                }

                int shown = 0;
                bool first = true;
                foreach (int encounterId in encounterIds)
                {
                    if (shown >= MaxEncountersPerCard)
                    {
                        sb.Append(", ... (+");
                        sb.Append(encounterIds.Count - shown);
                        sb.Append(')');
                        break;
                    }

                    if (!first)
                        sb.Append(", ");

                    sb.Append(GetEncounterName(encounterId, localization));
                    first = false;
                    shown++;
                }

                sb.AppendLine();
            }

            suffix = sb.ToString();
            return true;
        }

        private static Strings.Localization CurrentLocalization
        {
            get
            {
                Strings.Localization localization = Strings.GetCurrentLocalization();
                if (localization == Strings.Localization.Unset)
                    localization = Strings.targetLocalization;
                if (localization == Strings.Localization.Unset)
                    localization = Strings.Localization.English;
                return localization;
            }
        }

        private static string GetHeader(Strings.Localization localization) => localization switch
        {
            Strings.Localization.Japanese => "これらのカードを使用する Encounter:",
            Strings.Localization.Korean => "이 카드들을 사용하는 Encounter:",
            Strings.Localization.ChineseTC => "以下卡牌被這些 Encounter 依賴：",
            Strings.Localization.ChineseSC => "以下卡牌被这些 Encounter 依赖：",
            _ => "These cards are used by the following Encounters:"
        };

        private static string GetNone(Strings.Localization localization) => localization switch
        {
            Strings.Localization.Japanese => "なし",
            Strings.Localization.Korean => "없음",
            Strings.Localization.ChineseTC => "無",
            Strings.Localization.ChineseSC => "无",
            _ => "None"
        };

        private static string FormatStat(double value) =>
            value.ToString("0.##", CultureInfo.InvariantCulture);

        private static string GetNoTrait(Strings.Localization localization) => localization switch
        {
            Strings.Localization.Japanese => "特性なし",
            Strings.Localization.Korean => "특성 없음",
            Strings.Localization.ChineseTC => "無特性",
            Strings.Localization.ChineseSC => "无特性",
            _ => "No traits"
        };

        private static string GetTraitName(short traitId, Strings.Localization localization)
        {
            try
            {
                DynamicStringMapping mapping = ResourcesUtil.DynamicStringMapping;
                if (mapping != null)
                {
                    string name = mapping
                        .Get(DynamicStringTypeFlags.TraitName, localization, new TraitId(traitId))
                        .CreateString();

                    if (!string.IsNullOrWhiteSpace(name))
                        return name;
                }
            }
            catch
            {
                // ignored
            }

            return "[无特性]";
        }

        private static string GetCardName(int cardBaseId, Strings.Localization localization)
        {
            try
            {
                DynamicStringMapping mapping = ResourcesUtil.DynamicStringMapping;
                if (mapping != null)
                {
                    string name = mapping
                        .Get(DynamicStringTypeFlags.CardName, localization, cardBaseId)
                        .CreateString();

                    if (!string.IsNullOrWhiteSpace(name))
                        return name;
                }
            }
            catch
            {
                // 资源未加载或映射缺失时使用兜底文本。
            }

            return $"Card #{cardBaseId}";
        }

        private static string GetEncounterName(int encounterId, Strings.Localization localization)
        {
            try
            {
                DynamicStringMapping mapping = ResourcesUtil.DynamicStringMapping;
                if (mapping != null)
                {
                    string name = mapping
                        .Get(DynamicStringTypeFlags.EncounterName, localization, new EncounterId(encounterId))
                        .CreateString();

                    if (!string.IsNullOrWhiteSpace(name))
                        return $"{name} (#{encounterId})";
                }
            }
            catch
            {
                // 资源未加载或映射缺失时使用兜底文本。
            }

            string stringId = EncounterLootUtil.GetEncounterStringId(encounterId);
            return string.IsNullOrWhiteSpace(stringId)
                ? $"#{encounterId}"
                : $"{stringId} (#{encounterId})";
        }
    }
}