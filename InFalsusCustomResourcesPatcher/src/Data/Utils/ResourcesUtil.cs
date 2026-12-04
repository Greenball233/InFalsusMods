using System.Runtime.CompilerServices;
using ifapp.Game.Data;
using ifapp.Game.Data.Crafting;

namespace InFalsusCustomResourcesPatcher.Data.Utils;

public static class ResourcesUtil
{
    public static bool Initialized => GameData != null;

    public static GameData GameData
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => DataAccess._GAb;
    }

    public static DynamicStringMapping DynamicStringMapping
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => DataAccess._mAb;
    }

    public static EncounterDetails EncounterDetails
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => DataAccess._hAb;
    }

    public static RecipeSpecificationDetails RecipeSpecificationDetails
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => DataAccess._HAb;
    }
}