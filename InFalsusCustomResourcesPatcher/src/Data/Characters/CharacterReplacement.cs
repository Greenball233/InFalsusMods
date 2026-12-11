using ifapp.Game.Data;
using Str;
using UnityEngine;

namespace InFalsusCustomResourcesPatcher.Data.Characters;

/// <summary>
/// 一个角色的显示替换数据。
///
/// 文件约定：
/// - Characters/&lt;角色&gt;.txt 第一行 = 主界面角色名，空文件 = 空名字；
/// - Characters/&lt;角色&gt;.png = 主界面 / 结算左侧立绘；
/// - CardAvatars/&lt;角色&gt;.txt 第一行 = 卡牌上显示的角色名（不是卡牌名）；
/// - CardAvatars/&lt;角色&gt;.png = 卡牌界面角色头像。
/// </summary>
public sealed class CharacterReplacement
{
    public CharacterIdentifier Character { get; set; }

    public Strings.Key StringKey { get; set; }

    public Strings.Key UpperStringKey { get; set; }

    public bool HasHubName { get; set; }

    public IReadOnlyDictionary<Strings.Localization, string> HubNames { get; set; } =
        new Dictionary<Strings.Localization, string>();

    public bool HasCardName { get; set; }

    public IReadOnlyDictionary<Strings.Localization, string> CardNames { get; set; } =
        new Dictionary<Strings.Localization, string>();

    public Texture2D Standing { get; set; }

    public Texture2D CardAvatar { get; set; }

    // 目录结构不再提供逐角色层配置；立绘默认用第 0 层并隐藏其它层。
    public int StandingLayer => 0;

    public bool HideOtherStandingLayers => true;

    public bool HasStanding => Standing != null;

    public bool HasCardAvatar => CardAvatar != null;
}
