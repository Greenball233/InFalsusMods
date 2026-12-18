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
        get => DataAccess._fKb;
    }

    public static DynamicStringMapping DynamicStringMapping
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => DataAccess._KKb;
    }

    public static SongData SongData
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => DataAccess._iKb;
    }

    public static EncounterDetails EncounterDetails
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => DataAccess._FKb;
    }

    public static RecipeSpecificationDetails RecipeSpecificationDetails
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => DataAccess._gKb;
    }
}