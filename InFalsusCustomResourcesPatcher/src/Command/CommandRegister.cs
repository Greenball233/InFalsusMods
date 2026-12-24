using System.Text;
using ifapp.Game.Data;
using InFalsusConsole;
using InFalsusCustomResourcesPatcher.Data.Traits;
using InFalsusCustomResourcesPatcher.Data.Utils;
using Str;

namespace InFalsusCustomResourcesPatcher.Command;

public static class CommandRegister
{
    public static void Init()
    {
        CommandSet set = new CommandSet("customres", "In Falsus Custom Resources Patcher")
        {
            Description = "读取原版或自定义的某些数据"
        };
        set.Add(new ConsoleCommand("cardsearch", c =>
        {
            if (c.Arguments.Length > 1)
            {
                c.WriteErrorLine("不匹配的参数数量");
            }

            string pattern = c.Arguments.Length > 0 ? c.Arguments[0] : "";

            if (!ResourcesUtil.Initialized)
            {
                c.WriteErrorLine("游戏未初始化");
                return;
            }

            DynamicStringMapping mapping = ResourcesUtil.DynamicStringMapping;
            var cardBases = ResourcesUtil.GameData.baseCards;
            Strings.Localization currentLocalization = Strings.GetCurrentLocalization();
            List<string> results = new();
            foreach (CardInstance card in cardBases)
            {
                string s = mapping.Get(DynamicStringTypeFlags.CardName, currentLocalization, card.CardBaseId)
                    .CreateString();
                if (IsInvalidStringMappingValue(s)) continue;
                if (s.Contains(pattern, StringComparison.OrdinalIgnoreCase)) results.Add($"{card.CardBaseId} {s}");
            }

            if (results.Count > 0)
            {
                c.WriteLine($"找到{results.Count}张卡牌：\n" + string.Join("\n", results));
            }
            else
            {
                c.WriteLine("未找到任何卡牌");
            }
        }, "查找当前语言下名称包含给定字符串的卡牌。传入空字符串代表列出所有卡牌。", "cardsearch name", aliases: "cards"));
        set.Add(new ConsoleCommand("traitsearch", c =>
        {
            if (c.Arguments.Length > 1)
            {
                c.WriteErrorLine("不匹配的参数数量");
            }

            string pattern = c.Arguments[0];

            TraitSearch(pattern, c);
        }, "查找当前语言下名称包含给定字符串的特性。", "traitsearch name", aliases: "traits"));
        try
        {
            NativeConsole.LoadCommandSet(set);
        }
        catch (Exception e)
        {
            Plugin.Instance.Log.LogError("无法注册指令。");
            Plugin.Instance.Log.LogError(e);
        }

        set.Add(new ConsoleCommand("traitinfo", c =>
        {
            if (c.Arguments.Length < 1)
            {
                c.WriteErrorLine("空的参数");
            }

            List<string> invalidValues = new List<string>();
            List<(bool, object, TraitSpecification)> results = new();

            foreach (string s in c.Arguments)
            {
                bool isCustom = false;
                short traitId = -1;
                string customTraitId = "";
                TraitSpecification trait;
                if (short.TryParse(s, out traitId))
                {
                    if (!TraitIdRegistry.TryGet(traitId, out trait))
                    {
                        invalidValues.Add(s);
                        continue;
                    }
                }
                else
                {
                    if (!TraitIdRegistry.TryGetCustomTrait(s, out trait))
                    {
                        invalidValues.Add(s);
                        continue;
                    }

                    isCustom = true;
                    customTraitId = s;
                }

                results.Add((isCustom, isCustom ? customTraitId : traitId, trait));
            }

            if (invalidValues.Count > 0)
            {
                foreach (string invalidValue in invalidValues)
                {
                    c.WriteErrorLine("不合法的特性Id " + invalidValue);
                }

                return;
            }

            string pattern = "名称: {0}\n" +
                             "描述：{1}\n" +
                             "自定义：{2}\n" +
                             "具体效果：";
            string effectPattern = "效果：{0} ({1})\n" +
                                   "作用范围：{2}\n" +
                                   "参数：{3}";
            foreach ((bool isCustom, object obj, TraitSpecification trait) t in results)
            {
                bool isCustom = t.isCustom;
                TraitSpecification trait = t.trait;
                short traitId = t.isCustom ? (short)-1 : (short)t.obj;
                string customTraitId = t.isCustom ? (string)t.obj : "";
                StringBuilder sb = new StringBuilder();
                sb.AppendFormat(pattern,
                    isCustom ? TraitIdRegistry.GetCustomTraitName(customTraitId) : TraitIdRegistry.GetName(traitId),
                    isCustom
                        ? TraitIdRegistry.GetCustomTraitDescription(customTraitId)
                        : TraitIdRegistry.GetDescription(traitId),
                    isCustom ? "是" : "否");
                sb.Append("\n");
                TraitSpecificationEffect[] effects = trait.GetAllEffects();
                foreach (TraitSpecificationEffect effect in effects)
                {
                    sb.Append("    ");
                    sb.AppendFormat(effectPattern.Replace("\n", "\n    "),
                        TraitEffectToName.GetValueOrDefault(effect.TraitEffect, "错误:不存在"),
                        effect.TraitEffect,
                        GetActivationConditionInfo(effect.TraitActivationCondition),
                        effect.Parameter0
                    );
                }

                sb.Append("\n");

                c.WriteLine(sb.ToString());
            }
        }, "打印特定Trait的信息。传入数字表示原版Trait，否则为自定义Trait。", "traitinfo trait1 [trait2] ...", aliases: "traiti"));
    }

    private static void TraitSearch(string pattern, IWritable writable)
    {
        bool listAll = string.IsNullOrEmpty(pattern);

        if (!ResourcesUtil.Initialized)
        {
            writable.WriteErrorLine("游戏未初始化");
            return;
        }

        List<string> vanillaResults = new();

        IReadOnlyList<short> vanillaTraitIds = TraitIdRegistry.GetVanillaTraitIds();
        foreach (short traitId in vanillaTraitIds)
        {
            string s = TraitIdRegistry.GetName(traitId);
            if (IsInvalidStringMappingValue(s)) continue;
            if (listAll || s.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                vanillaResults.Add($"{traitId} {s}");
        }

        List<string> customResults = new();

        IReadOnlyList<string> customTraitStringIds = TraitIdRegistry.GetCustomTraitStringIds();
        foreach (string customTraitStringId in customTraitStringIds)
        {
            string s = TraitIdRegistry.GetCustomTraitName(customTraitStringId);
            if (IsInvalidStringMappingValue(s)) continue;
            if (listAll || s.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                customResults.Add($"{customTraitStringId} {s}");
        }

        int totalCount = customResults.Count + vanillaResults.Count;
        if (totalCount > 0)
        {
            writable.WriteLine($"{(listAll ? "共有" : "找到")}{totalCount}个特性：");
            bool b1 = vanillaResults.Count > 0;
            bool b2 = customResults.Count > 0;
            if (b1)
            {
                writable.WriteLine("原版：");
                writable.WriteLine(string.Join("\n", vanillaResults));
            }

            if (b1 & b2) writable.WriteLine("");
            if (b2)
            {
                writable.WriteLine("自定义：");
                writable.WriteLine(string.Join("\n", customResults));
            }
        }
        else
        {
            writable.WriteLine("未找到任何特性");
        }
    }

    private static bool IsInvalidStringMappingValue(this string s) =>
        string.IsNullOrEmpty(s) || s == "Missing String Mapping";

    private static readonly Dictionary<ushort, string> TraitEffectToName = typeof(TraitEffectId)
        .GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
        .Where(field => field.IsLiteral && field.FieldType == typeof(ushort))
        .ToDictionary(f => (ushort)f.GetRawConstantValue()!, f => f.Name);

    private static string GetActivationConditionInfo(TraitActivationCondition condition)
    {
        return condition switch
        {
            TraitActivationCondition.None => "无",
            TraitActivationCondition.WhenActivates => "卡牌所在阶段开始",
            TraitActivationCondition.WhenDeactivates => "卡牌所在阶段结束",
            TraitActivationCondition.WhenEnteringThisCardRange => "进入卡牌范围时",
            TraitActivationCondition.WhenExitingThisCardRange => "离开卡牌范围时",
            TraitActivationCondition.WhenCardInRangeActivates => "卡牌范围内的阶段开始",
            TraitActivationCondition.WhenCardInRangeDeactivates => "卡牌范围内的阶段结束",
            TraitActivationCondition.WhileSelfActive => "卡牌所在阶段内",
            TraitActivationCondition.WhileSelfNotActive => "卡牌所在阶段外",
            TraitActivationCondition.WhileInThisCardRange => "卡牌范围内",
            TraitActivationCondition.WhileNotInThisCardRange => "卡牌范围外",
            _ => throw new ArgumentOutOfRangeException(nameof(condition), condition, null)
        };
    }
}