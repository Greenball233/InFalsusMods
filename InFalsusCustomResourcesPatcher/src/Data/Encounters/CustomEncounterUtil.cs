using System.Globalization;
using _K;
using ifapp.Game.Data;
using ifapp.Game.Data.Crafting;
using ifapp.Game.NovelEngine.Model;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using InFalsusCustomResourcesPatcher.Data.Traits;
using InFalsusCustomResourcesPatcher.Data.Utils;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Str;

namespace InFalsusCustomResourcesPatcher.Data.Encounters;

/// <summary>
/// 自定义遭遇 JSON 的读取与装配。
///
/// Encounters 目录只保存定义；模板复制、卡牌构建、字段校验在这里完成，
/// Id 分配、持久化、EncounterDetails 注入和名称映射统一交给
/// <see cref="EncounterIdRegistry"/>。
///
/// 当前只支持 Freeplay（无 RewardData 映射）分组：
/// 自定义遭遇一律 EncounterScenarioType = 1、UnlockScenarioId = 0。
/// </summary>
public static class CustomEncounterUtil
{
    private static readonly JsonSerializerSettings JsonSettings = new()
    {
        MissingMemberHandling = MissingMemberHandling.Ignore,
        DateParseHandling = DateParseHandling.None
    };

    private static readonly object Sync = new();

    /// <summary>最近一次 <see cref="Refresh"/> 是否成功。</summary>
    public static bool LastRefreshSucceeded { get; private set; }

    /// <summary>
    /// 重新读取 Encounters 目录，构建注册请求并交给 <see cref="EncounterIdRegistry"/> 注入。
    /// </summary>
    public static bool Refresh()
    {
        lock (Sync)
        {
            LastRefreshSucceeded = false;
            try
            {
                if (!ResourcesUtil.Initialized)
                    return false;

                // 防止 AfterSaveAndAsset 早于 AssetLoadListener 的显式捕获：
                // 这里再补一次捕获也不会覆盖已经注入后的数组。
                EncounterIdRegistry.CaptureVanillaEncounters();

                EncounterDetails encounterDetails = ResourcesUtil.EncounterDetails;
                if (encounterDetails?.encounterDetails == null)
                    return false;

                if (EncounterIdRegistry.BaseEncounterCount <= 0)
                {
                    Plugin.Instance?.Log.LogError(
                        "原版 Encounter 数量尚未初始化：自定义遭遇必须在 AssetLoad 完成后刷新");
                    return false;
                }

                if (!EncounterIdRegistry.TryEnsureLoaded())
                {
                    // 存档还没加载时先跳过，等 AfterSaveAndAssetListener 再注入。
                    Plugin.Instance?.Log.LogDebug(
                        "自定义遭遇存档尚未就绪，本次跳过");
                    return false;
                }

                List<CustomEncounterDefinition> definitions = LoadDefinitions();
                var registrations = new List<CustomEncounterRegistration>(definitions.Count);

                foreach (CustomEncounterDefinition definition in definitions
                             .OrderBy(d => d.Id, StringComparer.Ordinal))
                {
                    try
                    {
                        if (TryBuildRegistration(encounterDetails, definition, out var registration))
                            registrations.Add(registration);
                    }
                    catch (Exception e)
                    {
                        Plugin.Instance?.Log.LogError(
                            $"自定义遭遇 \"{definition.Id}\" 加载失败: {e.Message}");
                    }
                }

                bool success = EncounterIdRegistry.RefreshCustomEncounters(registrations);

                Plugin.Instance?.Log.LogInfo(
                    $"自定义遭遇已刷新: {registrations.Count}/{definitions.Count} 个, " +
                    $"base={EncounterIdRegistry.BaseEncounterCount}, " +
                    $"encounters={encounterDetails.encounterDetails.Length}");

                LastRefreshSucceeded = success;
                return success;
            }
            catch (Exception e)
            {
                Plugin.Instance?.Log.LogError("刷新自定义遭遇失败");
                Plugin.Instance?.Log.LogError(e);
                return false;
            }
        }
    }

    private static List<CustomEncounterDefinition> LoadDefinitions()
    {
        var result = new List<CustomEncounterDefinition>();
        string root = Plugin.Instance.PluginRoot;
        string[] directories = new[]
            {
                Path.Combine(root, "Encounters")
            }
            .Where(Directory.Exists)
            .ToArray();

        if (directories.Length == 0)
        {
            Plugin.Instance?.Log.LogDebug(
                $"Encounters 目录不存在: {Path.Combine(root, "Encounters")}");
            return result;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string file in directories
                     .SelectMany(d =>
                         Directory.GetFiles(d, "*.json", SearchOption.AllDirectories).Concat(
                             Directory.GetFiles(d, "*.jsonc", SearchOption.AllDirectories)
                         ))
                     .OrderBy(f => f, StringComparer.Ordinal))
        {
            try
            {
                CustomEncounterDefinition definition =
                    JsonConvert.DeserializeObject<CustomEncounterDefinition>(
                        File.ReadAllText(file),
                        JsonSettings);
                if (definition == null || string.IsNullOrWhiteSpace(definition.Id))
                    throw new ArgumentException("Id 不可为空");

                definition.Id = definition.Id.Trim();
                if (!CustomIdUtil.IsValid(definition.Id, out string reason))
                    throw new ArgumentException($"Id 不合法：{reason}");
                if (!seen.Add(definition.Id))
                    throw new ArgumentException($"Id 重复: {definition.Id}");

                result.Add(definition);
            }
            catch (Exception e)
            {
                Exception error = e;
                while (error.InnerException != null)
                    error = error.InnerException;

                Plugin.Instance?.Log.LogError(
                    $"{file} 不是合法的自定义遭遇，已跳过: {error.Message}");
            }
        }

        return result;
    }

    private static bool TryBuildRegistration(
        EncounterDetails encounterDetails,
        CustomEncounterDefinition definition,
        out CustomEncounterRegistration registration)
    {
        registration = default;

        if (!TryResolveTemplate(encounterDetails, definition, out int templateId,
                out EncounterDetail template))
        {
            return false;
        }

        EncounterDetail detail = template;

        if (definition.Type.HasValue)
            detail.Type = definition.Type.Value;
        if (definition.ChronologicalIndex.HasValue)
            detail.ChronologicalIndex = definition.ChronologicalIndex.Value;

        // 逆向未找到实际读取路径，原版也全部为 0；不开放给 JSON。
        detail.FarChance = 0;
        detail.MissChance = 0;

        if (definition.BaseRolls.HasValue)
            detail.BaseRolls = definition.BaseRolls.Value;
        if (definition.DifficultyRating.HasValue)
            detail.DifficultyRating = definition.DifficultyRating.Value;

        ApplyAppearance(
            ref detail.PlayerCharacter,
            ref detail.PlayerPose,
            ref detail.PlayerOutfit,
            ref detail.PlayerExpression,
            ref detail.PlayerBind,
            definition.Player,
            definition.Id,
            "Player");

        ApplyAppearance(
            ref detail.OpponentCharacter,
            ref detail.OpponentPose,
            ref detail.OpponentOutfit,
            ref detail.OpponentExpression,
            ref detail.OpponentBind,
            definition.Opponent,
            definition.Id,
            "Opponent");

        // reflect 是对手镜像：外观也必须左右一致。
        MirrorReflectAppearance(ref detail, definition);

        ApplyCards(ref detail, definition);

        // 当前版本只做 Freeplay：必须进入遭遇选择列表，但不挂 RewardData / 剧情。
        detail.EncounterScenarioType = (_Jh)1;
        detail.UnlockScenarioId = default;
        detail.Id = default;

        if (!ValidateDetail(detail, definition.Id))
            return false;

        ResolveNames(
            definition,
            templateId,
            detail,
            out DynamicStringMapping.TextMappingValues name,
            out DynamicStringMapping.TextMappingValues opponentName);

        CustomLootTableRegistration lootTable = definition.LootTable != null
            ? BuildLootTable(definition)
            : CopyTemplateLootTable(templateId, template.LootTableIndex);

        registration = new CustomEncounterRegistration(
            definition.Id,
            detail,
            name,
            opponentName,
            lootTable);

        return true;
    }

    /// <summary>
    /// 解析遭遇名 / 对手名。
    ///
    /// Type = reflect 时，对手是玩家角色的镜像：
    /// - 玩家侧显式 Name 优先于角色翻译名；
    /// - 对手侧显式 OpponentName 优先于角色翻译名；
    /// - 玩家侧和对手侧都修改时，玩家侧优先；
    /// - 两侧都没有显式名称时，直接使用有效角色的翻译名，而不是模板的标题。
    /// 对手名从角色名派生时使用大写角色名。
    /// </summary>
    private static void ResolveNames(
        CustomEncounterDefinition definition,
        int templateId,
        in EncounterDetail detail,
        out DynamicStringMapping.TextMappingValues name,
        out DynamicStringMapping.TextMappingValues opponentName)
    {
        DynamicStringMapping mapping = ResourcesUtil.DynamicStringMapping;
        DynamicStringMapping.TextMappingValues templateName = mapping == null
            ? null
            : CloneText(GetTemplateText(mapping.encounterIdTypeMapping, templateId));
        DynamicStringMapping.TextMappingValues templateOpponentName = mapping == null
            ? null
            : CloneText(GetTemplateText(mapping.encounterOpponentNameTypeMapping, templateId));

        if (detail.Type != _Kh._RAb)
        {
            name = definition.Name ??
                   templateName ??
                   DynamicStringMappingHelper.CreateLocalizedTextInstance(definition.Id);
            opponentName = definition.OpponentName ??
                           templateOpponentName ??
                           name;
            return;
        }

        bool playerSideModified =
            definition.Name != null || definition.Player?.Character.HasValue == true;
        bool opponentSideModified =
            definition.OpponentName != null || definition.Opponent?.Character.HasValue == true;

        DynamicStringMapping.TextMappingValues playerName =
            GetCharacterName(detail.PlayerCharacter, upper: false);
        DynamicStringMapping.TextMappingValues opponentNameValue =
            GetCharacterName(detail.OpponentCharacter, upper: false);
        DynamicStringMapping.TextMappingValues playerUpperCase =
            GetCharacterName(detail.PlayerCharacter, upper: true);
        DynamicStringMapping.TextMappingValues opponentUpperCase =
            GetCharacterName(detail.OpponentCharacter, upper: true);

        DynamicStringMapping.TextMappingValues playerEncounterName =
            definition.Name ?? playerName;
        DynamicStringMapping.TextMappingValues opponentEncounterName =
            definition.OpponentName ?? opponentNameValue;
        DynamicStringMapping.TextMappingValues playerOpponentName =
            definition.Name ?? playerUpperCase;
        DynamicStringMapping.TextMappingValues opponentOpponentName =
            definition.OpponentName ?? opponentUpperCase;

        DynamicStringMapping.TextMappingValues resolvedName;
        if (playerSideModified)
            resolvedName = playerEncounterName;
        else if (opponentSideModified)
            resolvedName = opponentEncounterName;
        else
            resolvedName = playerName ?? opponentNameValue;

        name = resolvedName ??
               templateName ??
               DynamicStringMappingHelper.CreateLocalizedTextInstance(definition.Id);

        DynamicStringMapping.TextMappingValues resolvedOpponentName;
        if (playerSideModified)
            resolvedOpponentName = playerOpponentName;
        else if (opponentSideModified)
            resolvedOpponentName = opponentOpponentName;
        else
            resolvedOpponentName = playerUpperCase ?? opponentUpperCase;

        opponentName = resolvedOpponentName ??
                       templateOpponentName ??
                       name;
    }

    private static DynamicStringMapping.TextMappingValues GetCharacterName(
        CharacterIdentifier character,
        bool upper)
    {
        if (!TryGetCharacterNameKey(character, upper, out Strings.Key key))
            return null;

        try
        {
            var mappings = Strings.keyToMapping;
            if (mappings != null &&
                mappings.TryGetValue(key, out StringsMapping.TextMapping text))
            {
                return new DynamicStringMapping.TextMappingValues
                {
                    English = text.English,
                    Japanese = text.Japanese,
                    Korean = text.Korean,
                    TraditionalChinese = text.TraditionalChinese,
                    SimplifiedChinese = text.SimplifiedChinese
                };
            }

            return DynamicStringMappingHelper.CreateLocalizedTextInstance(Strings.Get(key));
        }
        catch (Exception e)
        {
            Plugin.Instance?.Log.LogWarning(
                $"无法读取角色名 {character}: {e.Message}");
            return null;
        }
    }

    private static bool TryGetCharacterNameKey(
        CharacterIdentifier character,
        bool upper,
        out Strings.Key key)
    {
        key = default;

        string name = character.ToString();
        if (character is CharacterIdentifier.GhostManFemale or
            CharacterIdentifier.GhostManMale or
            CharacterIdentifier.GhostManStudent)
        {
            name = nameof(CharacterIdentifier.GhostMan);
        }

        if (upper)
            name += "Upper";

        return Enum.TryParse(name, false, out key);
    }

    private static DynamicStringMapping.TextMappingValues CloneText(
        DynamicStringMapping.TextMappingValues text)
    {
        if (text == null)
            return null;

        return new DynamicStringMapping.TextMappingValues
        {
            English = text.English,
            Japanese = text.Japanese,
            Korean = text.Korean,
            TraditionalChinese = text.TraditionalChinese,
            SimplifiedChinese = text.SimplifiedChinese
        };
    }

    private static DynamicStringMapping.TextMappingValues GetTemplateText(
        DynamicStringMapping.StringTypeMapping<EncounterId> mapping,
        int templateEncounterId)
    {
        if (mapping?.Ids == null || mapping.IdValues == null)
            return null;

        var templateId = new EncounterId { Value = templateEncounterId };
        int count = Math.Min(mapping.Ids.Count, mapping.IdValues.Count);

        for (int i = 0; i < count; i++)
        {
            if (mapping.Ids[i].Equals(templateId))
                return mapping.IdValues[i];
        }

        return null;
    }

    private static bool TryResolveTemplate(
        EncounterDetails encounterDetails,
        CustomEncounterDefinition definition,
        out int templateId,
        out EncounterDetail template)
    {
        templateId = 0;
        template = default;

        int limit = EncounterIdRegistry.BaseEncounterCount;
        if (limit <= 0 || limit > encounterDetails.encounterDetails.Length)
            limit = encounterDetails.encounterDetails.Length;

        if (definition.TemplateEncounterId > 0)
        {
            if (!TryGetEncounter(encounterDetails, definition.TemplateEncounterId, out template))
            {
                Plugin.Instance?.Log.LogError(
                    $"自定义遭遇 \"{definition.Id}\" 的模板 {definition.TemplateEncounterId} 不存在");
                return false;
            }

            templateId = definition.TemplateEncounterId;
            return true;
        }

        // 优先选择可进入 Freeplay 的完整原版遭遇作为模板。
        for (int i = 1; i < limit; i++)
        {
            EncounterDetail candidate = encounterDetails.encounterDetails[i];
            if (candidate.Id.Value != i)
                continue;
            if (candidate.EncounterScenarioType != (_Jh)1)
                continue;
            if (!HasValidCards(candidate))
                continue;
            if (!HasValidLootTables(candidate))
                continue;

            templateId = i;
            template = candidate;
            return true;
        }

        // 退而求其次：任意 Id 与下标一致、LootTable 完整的原版遭遇。
        for (int i = 1; i < limit; i++)
        {
            EncounterDetail candidate = encounterDetails.encounterDetails[i];
            if (candidate.Id.Value != i)
                continue;
            if (!HasValidLootTables(candidate))
                continue;

            templateId = i;
            template = candidate;
            return true;
        }

        Plugin.Instance?.Log.LogError(
            $"自定义遭遇 \"{definition.Id}\" 找不到可用的原版模板；请显式设置 TemplateEncounterId");
        return false;
    }

    private static bool TryGetEncounter(
        EncounterDetails encounterDetails,
        int encounterId,
        out EncounterDetail detail)
    {
        detail = default;
        if (encounterId <= 0 || encounterId >= encounterDetails.encounterDetails.Length)
            return false;

        EncounterDetail candidate = encounterDetails.encounterDetails[encounterId];
        if (candidate.Id.Value != encounterId)
            return false;

        detail = candidate;
        return true;
    }

    private static void ApplyAppearance(
        ref CharacterIdentifier character,
        ref CharacterPose pose,
        ref CharacterOutfitPart outfit,
        ref CharacterExpression expression,
        ref BindType bind,
        CustomEncounterAppearance appearance,
        string encounterId,
        string side)
    {
        if (appearance == null)
            return;

        if (appearance.Character.HasValue)
        {
            EnsureDefined(appearance.Character.Value, encounterId, side, nameof(appearance.Character));
            character = appearance.Character.Value;
        }

        if (appearance.Pose.HasValue)
        {
            EnsureDefined(appearance.Pose.Value, encounterId, side, nameof(appearance.Pose));
            pose = appearance.Pose.Value;
        }

        if (appearance.Outfit.HasValue)
        {
            EnsureDefined(appearance.Outfit.Value, encounterId, side, nameof(appearance.Outfit));
            outfit = appearance.Outfit.Value;
        }

        if (appearance.Expression.HasValue)
        {
            EnsureDefined(appearance.Expression.Value, encounterId, side, nameof(appearance.Expression));
            expression = appearance.Expression.Value;
        }

        if (appearance.Bind.HasValue)
        {
            EnsureDefined(appearance.Bind.Value, encounterId, side, nameof(appearance.Bind));
            bind = appearance.Bind.Value;
        }
    }

    private static void MirrorReflectAppearance(
        ref EncounterDetail detail,
        CustomEncounterDefinition definition)
    {
        if (detail.Type != _Kh._RAb)
            return;

        CharacterIdentifier character;
        CharacterPose pose;
        CharacterOutfitPart outfit;
        CharacterExpression expression;
        BindType bind;

        if (definition.Player != null)
        {
            character = detail.PlayerCharacter;
            pose = detail.PlayerPose;
            outfit = detail.PlayerOutfit;
            expression = detail.PlayerExpression;
            bind = detail.PlayerBind;
        }
        else if (definition.Opponent != null)
        {
            // 只覆盖对手侧给出的字段；其余继续用模板玩家侧，避免拿到模板对手的空姿势。
            character = definition.Opponent.Character.HasValue
                ? detail.OpponentCharacter
                : detail.PlayerCharacter;
            pose = definition.Opponent.Pose.HasValue
                ? detail.OpponentPose
                : detail.PlayerPose;
            outfit = definition.Opponent.Outfit.HasValue
                ? detail.OpponentOutfit
                : detail.PlayerOutfit;
            expression = definition.Opponent.Expression.HasValue
                ? detail.OpponentExpression
                : detail.PlayerExpression;
            bind = definition.Opponent.Bind.HasValue
                ? detail.OpponentBind
                : detail.PlayerBind;
        }
        else
        {
            // 双方都没有显式外观时，以模板玩家侧为准。
            character = detail.PlayerCharacter;
            pose = detail.PlayerPose;
            outfit = detail.PlayerOutfit;
            expression = detail.PlayerExpression;
            bind = detail.PlayerBind;
        }

        detail.PlayerCharacter = character;
        detail.PlayerPose = pose;
        detail.PlayerOutfit = outfit;
        detail.PlayerExpression = expression;
        detail.PlayerBind = bind;

        detail.OpponentCharacter = character;
        detail.OpponentPose = pose;
        detail.OpponentOutfit = outfit;
        detail.OpponentExpression = expression;
        detail.OpponentBind = bind;
    }

    private static void ApplyCards(ref EncounterDetail detail, CustomEncounterDefinition definition)
    {
        List<CustomEncounterCardDefinition> cards = definition.Cards;
        if (cards == null || cards.Count == 0)
            return;

        if (cards.Count > 5)
            throw new ArgumentException("Cards 最多只能有 5 项");

        for (int i = 0; i < cards.Count; i++)
        {
            CustomEncounterCardDefinition cardDefinition = cards[i];
            if (cardDefinition == null)
                continue;

            CardInstance templateCard = GetCard(detail, i);
            CardInstance card = BuildCard(templateCard, cardDefinition, i);
            SetCard(ref detail, i, card);
        }
    }

    private static CardInstance BuildCard(
        CardInstance templateCard,
        CustomEncounterCardDefinition definition,
        int index)
    {
        int cardBaseId = definition.CardBaseId ?? templateCard.CardBaseId;
        if (cardBaseId <= 0)
            throw new ArgumentException($"Cards[{index}].CardBaseId 无效");

        CardColorType? color = ResolveColor(index, definition.Color);
        double power = definition.Power ?? templateCard.BasePower;
        double fortitude = definition.Fortitude ?? templateCard.BaseFortitude;
        int rangeStart = definition.RangeStart ?? templateCard.BaseRangeOffsetStart;
        int rangeEnd = definition.RangeEnd ?? templateCard.BaseRangeOffsetEnd;

        short[] traits = definition.Traits != null
            ? ResolveTraits(definition.Traits, index)
            : GetTemplateTraits(templateCard);

        return CardUtil.Make(cardBaseId, color, power, fortitude, rangeStart, rangeEnd, traits);
    }

    private static CardColorType? ResolveColor(int cardIndex, JToken color)
    {
        if (color.Type is JTokenType.Null or JTokenType.Undefined) return null;
        if (color.Type == JTokenType.String &&
            Enum.TryParse<CardColorType>(color.ToString(), true, out var res)) return res;
        if (color.Type == JTokenType.Integer && ParseIntegerSafely(color, out var i) &&
            Enum.IsDefined((CardColorType) i)) return (CardColorType) i;
        throw new ArgumentException($"Cards[{cardIndex}] 的 color 必须是合法的数字或字符串");
    }

    private static bool ParseIntegerSafely(JToken jToken, out int value)
    {
        try
        {
            value = jToken.ToObject<int>();
            return true;
        }
        catch (OverflowException e)
        {
            value = 0;
            return false;
        }
    }

    private static short[] ResolveTraits(
        IReadOnlyList<JToken> tokens,
        int cardIndex)
    {
        var result = new List<short>(tokens.Count);
        for (int i = 0; i < tokens.Count; i++)
        {
            JToken token = tokens[i];
            if (token == null || token.Type is JTokenType.Null or JTokenType.Undefined)
                continue;

            string raw = token.Type switch
            {
                JTokenType.Integer => token.Value<long>().ToString(CultureInfo.InvariantCulture),
                JTokenType.String => token.Value<string>(),
                _ => throw new ArgumentException(
                    $"Cards[{cardIndex}].Traits[{i}] 必须是数字或字符串")
            };

            if (!TraitIdRegistry.TryResolveTraitId(raw, out short traitId))
                throw new ArgumentException(
                    $"Cards[{cardIndex}].Traits[{i}] 无法解析为 Trait: {raw}");

            result.Add(traitId);
        }

        if (result.Count > 3)
            throw new ArgumentException($"Cards[{cardIndex}].Traits 最多只能有 3 个");

        return result.ToArray();
    }

    private static short[] GetTemplateTraits(CardInstance card)
    {
        var result = new List<short>(3);
        if (card.TraitSlotType1 != 0 && card.TraitId1 > 0)
            result.Add(card.TraitId1);
        if (card.TraitSlotType2 != 0 && card.TraitId2 > 0)
            result.Add(card.TraitId2);
        if (card.TraitSlotType3 != 0 && card.TraitId3 > 0)
            result.Add(card.TraitId3);

        return result.ToArray();
    }

    private static bool ValidateDetail(in EncounterDetail detail, string encounterId)
    {
        if (!Enum.IsDefined(typeof(_Kh), detail.Type))
        {
            Plugin.Instance?.Log.LogError($"自定义遭遇 \"{encounterId}\" 的 Type 无效");
            return false;
        }

        if (!Enum.IsDefined(typeof(_Jh), detail.EncounterScenarioType))
        {
            Plugin.Instance?.Log.LogError($"自定义遭遇 \"{encounterId}\" 的 EncounterScenarioType 无效");
            return false;
        }

        if (!HasValidCards(detail))
        {
            Plugin.Instance?.Log.LogError(
                $"自定义遭遇 \"{encounterId}\" 的敌方卡牌无效；5 张卡都需要 CardBaseId > 0 且非 Colorless");
            return false;
        }

        return true;
    }

    private static bool HasValidLootTables(in EncounterDetail detail)
    {
        int index = detail.LootTableIndex;
        return EncounterLootUtil.GetLootTable(index) != null &&
               EncounterLootUtil.GetTraitTable(index) != null &&
               EncounterLootUtil.GetFirstClearTable(index) != null;
    }

    private static bool HasValidCards(in EncounterDetail detail)
    {
        for (int i = 0; i < 5; i++)
        {
            CardInstance card = GetCard(detail, i);
            if (card.CardBaseId <= 0)
                return false;
            if (card.CardColorType == CardColorType.Colorless)
                return false;
        }

        return true;
    }

    private static CardInstance GetCard(in EncounterDetail detail, int index)
    {
        return index switch
        {
            0 => detail.Card0,
            1 => detail.Card1,
            2 => detail.Card2,
            3 => detail.Card3,
            4 => detail.Card4,
            _ => throw new ArgumentOutOfRangeException(nameof(index))
        };
    }

    private static void SetCard(ref EncounterDetail detail, int index, CardInstance card)
    {
        switch (index)
        {
            case 0:
                detail.Card0 = card;
                break;
            case 1:
                detail.Card1 = card;
                break;
            case 2:
                detail.Card2 = card;
                break;
            case 3:
                detail.Card3 = card;
                break;
            case 4:
                detail.Card4 = card;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(index));
        }
    }

    private static CustomLootTableRegistration BuildLootTable(
        CustomEncounterDefinition definition)
    {
        CustomEncounterLootTableDefinition loot = definition.LootTable;

        LootIotaTableRow[] iotaRows = BuildIotaRows(loot.IotaRows);
        LootTraitTableRow[] traitRows = BuildTraitRows(loot.TraitRows);
        LootFirstClearTableRow[] firstClearRows =
            BuildFirstClearRows(loot.FirstClearRows);

        int iotaTotalWeight = SumWeights(iotaRows.Select(row => row.Weight), "IotaRows");
        int traitTotalWeight = SumWeights(traitRows.Select(row => row.Weight), "TraitRows");

        if (iotaRows.Length > 0 && iotaTotalWeight <= 0)
            throw new ArgumentException("LootTable.IotaRows 的 Weight 总和必须大于 0");
        if (traitRows.Length > 0 && traitTotalWeight <= 0)
            throw new ArgumentException("LootTable.TraitRows 的 Weight 总和必须大于 0");

        return new CustomLootTableRegistration(
            iotaRows,
            iotaTotalWeight,
            traitRows,
            traitTotalWeight,
            firstClearRows);
    }

    private static CustomLootTableRegistration CopyTemplateLootTable(
        int templateEncounterId,
        int templateLootTableIndex)
    {
        LootIotaTable iotaTable = EncounterLootUtil.GetLootTable(templateLootTableIndex);
        LootTraitTable traitTable = EncounterLootUtil.GetTraitTable(templateLootTableIndex);
        LootFirstClearTable firstClearTable =
            EncounterLootUtil.GetFirstClearTable(templateLootTableIndex);

        if (iotaTable == null || traitTable == null || firstClearTable == null)
        {
            throw new ArgumentException(
                $"模板遭遇 {templateEncounterId} 的 LootTable {templateLootTableIndex} 不完整，" +
                "无法复制；请在 JSON 中显式指定 LootTable");
        }

        LootIotaTableRow[] iotaRows = CopyIotaRows(iotaTable.Rows);
        LootTraitTableRow[] traitRows = CopyTraitRows(traitTable.Rows);
        LootFirstClearTableRow[] firstClearRows = CopyFirstClearRows(firstClearTable.Rows);

        int iotaTotalWeight = SumWeights(iotaRows.Select(row => row.Weight), "IotaRows");
        int traitTotalWeight = SumWeights(traitRows.Select(row => row.Weight), "TraitRows");

        return new CustomLootTableRegistration(
            iotaRows,
            iotaTotalWeight,
            traitRows,
            traitTotalWeight,
            firstClearRows);
    }

    private static LootIotaTableRow[] CopyIotaRows(Il2CppStructArray<LootIotaTableRow> rows)
    {
        if (rows == null)
            return new LootIotaTableRow[0];

        var result = new LootIotaTableRow[rows.Length];
        for (int i = 0; i < rows.Length; i++)
        {
            LootIotaTableRow row = rows[i];
            // 复制到新下标后，默认让 TraitTableIndex 指向新的 LootTraitTable。
            row.TraitTableIndex = -1;
            result[i] = row;
        }

        if (result.Length > 64)
            throw new ArgumentException("模板的 LootIotaTable 超过 64 行，无法复制");

        return result;
    }

    private static LootTraitTableRow[] CopyTraitRows(Il2CppStructArray<LootTraitTableRow> rows)
    {
        if (rows == null)
            return new LootTraitTableRow[0];

        var result = new LootTraitTableRow[rows.Length];
        for (int i = 0; i < rows.Length; i++)
            result[i] = rows[i];

        return result;
    }

    private static LootFirstClearTableRow[] CopyFirstClearRows(
        Il2CppStructArray<LootFirstClearTableRow> rows)
    {
        if (rows == null)
            return new LootFirstClearTableRow[0];

        var result = new LootFirstClearTableRow[rows.Length];
        for (int i = 0; i < rows.Length; i++)
            result[i] = rows[i];

        return result;
    }

    private static LootIotaTableRow[] BuildIotaRows(
        IReadOnlyList<CustomLootIotaRow> rows)
    {
        var result = new List<LootIotaTableRow>(rows?.Count ?? 0);
        if (rows != null)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                CustomLootIotaRow row = rows[i];
                if (row == null)
                    throw new ArgumentException($"LootTable.IotaRows[{i}] 不能为 null");

                if (row.Weight < 0)
                    throw new ArgumentException($"LootTable.IotaRows[{i}].Weight 不能为负数");

                if (!IsValidIotaId(row.IotaId))
                    throw new ArgumentException(
                        $"LootTable.IotaRows[{i}].IotaId {row.IotaId} 不存在");

                if (row.MinPotency < 0 ||
                    row.MaxPotency < row.MinPotency)
                {
                    throw new ArgumentException(
                        $"LootTable.IotaRows[{i}] 的效能范围无效: {row.MinPotency}..{row.MaxPotency}");
                }

                if (row.TraitRolls is < 0 or > 3)
                    throw new ArgumentException(
                        $"LootTable.IotaRows[{i}].TraitRolls 必须在 0..3 之间");

                int traitTableIndex = row.TraitTableIndex ?? -1;
                if (traitTableIndex < -1)
                    throw new ArgumentException(
                        $"LootTable.IotaRows[{i}].TraitTableIndex 不能为负数");

                result.Add(new LootIotaTableRow
                {
                    Weight = row.Weight,
                    IotaId = new IotaId { Value = (ushort)row.IotaId },
                    MinPotency = row.MinPotency,
                    MaxPotency = row.MaxPotency,
                    TraitRolls = row.TraitRolls,
                    TraitTableIndex = traitTableIndex
                });
            }
        }

        if (result.Count > 64)
            throw new ArgumentException("LootTable.IotaRows 最多只能有 64 行");

        return result.ToArray();
    }

    private static LootTraitTableRow[] BuildTraitRows(
        IReadOnlyList<CustomLootTraitRow> rows)
    {
        var result = new List<LootTraitTableRow>(rows?.Count ?? 0);
        if (rows != null)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                CustomLootTraitRow row = rows[i];
                if (row == null)
                    throw new ArgumentException($"LootTable.TraitRows[{i}] 不能为 null");

                if (row.Weight < 0)
                    throw new ArgumentException($"LootTable.TraitRows[{i}].Weight 不能为负数");

                short traitId = ResolveTraitId(
                    row.TraitId,
                    $"LootTable.TraitRows[{i}].TraitId",
                    allowNone: false);

                result.Add(new LootTraitTableRow
                {
                    Weight = row.Weight,
                    TraitId = new TraitId { Value = traitId }
                });
            }
        }

        return result.ToArray();
    }

    private static LootFirstClearTableRow[] BuildFirstClearRows(
        IReadOnlyList<CustomLootFirstClearRow> rows)
    {
        var result = new List<LootFirstClearTableRow>(rows?.Count ?? 0);
        if (rows != null)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                CustomLootFirstClearRow row = rows[i];
                if (row == null)
                    throw new ArgumentException($"LootTable.FirstClearRows[{i}] 不能为 null");

                if (row.Count < 0)
                    throw new ArgumentException(
                        $"LootTable.FirstClearRows[{i}].Count 不能为负数");

                if (!IsValidIotaId(row.IotaId))
                    throw new ArgumentException(
                        $"LootTable.FirstClearRows[{i}].IotaId {row.IotaId} 不存在");

                if (row.Potency < 0)
                    throw new ArgumentException(
                        $"LootTable.FirstClearRows[{i}].Potency 不能为负数");

                result.Add(new LootFirstClearTableRow
                {
                    Count = row.Count,
                    IotaId = new IotaId { Value = (ushort)row.IotaId },
                    Potency = row.Potency,
                    TraitId1 = new TraitId
                    {
                        Value = ResolveTraitId(
                            row.TraitId1,
                            $"LootTable.FirstClearRows[{i}].TraitId1", allowNone: true)
                    },
                    TraitId2 = new TraitId
                    {
                        Value = ResolveTraitId(
                            row.TraitId2,
                            $"LootTable.FirstClearRows[{i}].TraitId2", allowNone: true)
                    },
                    TraitId3 = new TraitId
                    {
                        Value = ResolveTraitId(
                            row.TraitId3,
                            $"LootTable.FirstClearRows[{i}].TraitId3", allowNone: true)
                    }
                });
            }
        }

        return result.ToArray();
    }

    private static short ResolveTraitId(
        JToken token,
        string field,
        bool allowNone)
    {
        if (token == null || token.Type is JTokenType.Null or JTokenType.Undefined)
        {
            if (allowNone)
                return 0;

            throw new ArgumentException($"{field} 不能为空");
        }

        string raw = token.Type switch
        {
            JTokenType.Integer => token.Value<long>().ToString(CultureInfo.InvariantCulture),
            JTokenType.String => token.Value<string>(),
            _ => throw new ArgumentException($"{field} 必须是数字或字符串")
        };

        if (!TraitIdRegistry.TryResolveTraitId(raw, out short traitId) || traitId <= 0)
        {
            if (allowNone && raw.Trim() == "0")
                return 0;

            throw new ArgumentException($"{field} 无法解析为 Trait: {raw}");
        }

        return traitId;
    }

    private static int SumWeights(
        IEnumerable<int> weights,
        string field)
    {
        int total = 0;
        foreach (int weight in weights)
        {
            try
            {
                total = checked(total + weight);
            }
            catch (OverflowException)
            {
                throw new ArgumentException(
                    $"LootTable.{field} 的 Weight 总和超出 int 范围");
            }
        }

        return total;
    }

    private static bool IsValidIotaId(int iotaId)
    {
        if (iotaId <= 0 || iotaId > ushort.MaxValue)
            return false;

        var iotas = ResourcesUtil.RecipeSpecificationDetails?.sparseIotas;
        return iotas != null && iotaId < iotas.Length && iotas[iotaId] != null;
    }

    private static void EnsureDefined<T>(T value, string encounterId, string side, string field)
        where T : struct, Enum
    {
        if (!Enum.IsDefined(typeof(T), value))
            throw new ArgumentException($"{side}.{field} 的值 {value} 无效");
    }
}