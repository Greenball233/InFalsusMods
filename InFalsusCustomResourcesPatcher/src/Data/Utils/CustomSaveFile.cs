using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using _l;
using ifapp.Game.Data;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using InFalsusCustomResourcesPatcher.Data.Traits;
using Il2CppDictionary = Il2CppSystem.Collections.Generic.Dictionary<string, string>;

namespace InFalsusCustomResourcesPatcher.Data.Utils;

/// <summary>
/// custom_traits.sav 的自有 MemoryPack 数据类型。
/// 线格式与 MemoryPack 1.22 默认（UTF-8）生成的 2 成员对象一致：
/// byte memberCount=2 + int32 Version + Dictionary&lt;string, int&gt;。
/// 这里手写编解码，避免引入第二份 MemoryPack 运行时与原游戏 MemoryPack.dll 冲突。
/// </summary>
public sealed class CustomTraitIdSaveData
{
    public int Version { get; set; } = 1;

    public Dictionary<string, int> TraitIds { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>
/// custom_encounters.sav 的自有 MemoryPack 数据类型。
/// 线格式与 <see cref="CustomTraitIdSaveData"/> 相同。
/// </summary>
public sealed class CustomEncounterIdSaveData
{
    public int Version { get; set; } = 1;

    public Dictionary<string, int> EncounterIds { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>
/// 仅读写自有 MemoryPack 线格式；旧版借用游戏 SingleFileSaveDataV2 的文件仍由原游戏 MemoryPack 兜底读取。
/// </summary>
public static class CustomSaveFile
{
    public static byte[] Serialize<T>(T value)
        where T : class
    {
        return value switch
        {
            CustomTraitIdSaveData traitData => SerializeMapping(traitData.Version, traitData.TraitIds),
            CustomEncounterIdSaveData encounterData => SerializeMapping(
                encounterData.Version, encounterData.EncounterIds),
            null => throw new ArgumentNullException(nameof(value)),
            _ => throw new NotSupportedException(
                $"不支持的存档类型: {typeof(T).FullName}")
        };
    }

    public static T Deserialize<T>(byte[] bytes)
        where T : class
    {
        if (typeof(T) == typeof(CustomTraitIdSaveData))
        {
            (int version, Dictionary<string, int> mapping) = DeserializeMapping(bytes);
            if (mapping == null)
                return null;

            return (T)(object)new CustomTraitIdSaveData
            {
                Version = version,
                TraitIds = mapping
            };
        }

        if (typeof(T) == typeof(CustomEncounterIdSaveData))
        {
            (int version, Dictionary<string, int> mapping) = DeserializeMapping(bytes);
            if (mapping == null)
                return null;

            return (T)(object)new CustomEncounterIdSaveData
            {
                Version = version,
                EncounterIds = mapping
            };
        }

        throw new NotSupportedException($"不支持的存档类型: {typeof(T).FullName}");
    }

    private static byte[] SerializeMapping(int version, Dictionary<string, int> mapping)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);

        // MemoryPack object header: member count = 2（Version, Ids）。
        writer.Write((byte)2);
        writer.Write(version);

        if (mapping == null)
        {
            writer.Write(-1);
            return stream.ToArray();
        }

        KeyValuePair<string, int>[] pairs = mapping
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .ToArray();

        writer.Write(pairs.Length);
        foreach (KeyValuePair<string, int> pair in pairs)
        {
            WriteMemoryPackString(writer, pair.Key);
            writer.Write(pair.Value);
        }

        return stream.ToArray();
    }

    private static (int Version, Dictionary<string, int> Mapping) DeserializeMapping(byte[] bytes)
    {
        if (bytes == null || bytes.Length == 0)
            throw new InvalidDataException("存档文件为空");

        int offset = 0;
        byte memberCount = ReadByte(bytes, ref offset);
        if (memberCount == byte.MaxValue)
            return (0, null);

        if (memberCount > 2)
            throw new InvalidDataException($"无效的 MemoryPack 对象成员数: {memberCount}");

        int version = 0;
        if (memberCount >= 1)
            version = ReadInt32(bytes, ref offset);

        Dictionary<string, int> mapping = null;
        if (memberCount >= 2)
        {
            int count = ReadInt32(bytes, ref offset);
            if (count < -1)
                throw new InvalidDataException($"无效的 Dictionary 长度: {count}");

            if (count >= 0)
            {
                if (count > (bytes.Length - offset) / 5)
                    throw new InvalidDataException($"Dictionary 长度超出文件大小: {count}");

                mapping = new Dictionary<string, int>(count, StringComparer.Ordinal);
                for (int i = 0; i < count; i++)
                {
                    string key = ReadMemoryPackString(bytes, ref offset);
                    int value = ReadInt32(bytes, ref offset);
                    if (key == null)
                        throw new InvalidDataException("Dictionary 的键为 null");
                    mapping[key] = value;
                }
            }
        }

        if (offset != bytes.Length)
            throw new InvalidDataException($"存在未解析的尾部数据: {bytes.Length - offset} 字节");

        return (version, mapping ?? new Dictionary<string, int>(StringComparer.Ordinal));
    }

    private static void WriteMemoryPackString(BinaryWriter writer, string value)
    {
        if (value == null)
        {
            writer.Write(-1);
            return;
        }

        if (value.Length == 0)
        {
            writer.Write(0);
            return;
        }

        byte[] utf8 = Encoding.UTF8.GetBytes(value);
        // MemoryPack 默认 UTF-8 字符串格式：~utf8ByteCount (int32), utf16CharCount (int32), utf8 bytes。
        writer.Write(~utf8.Length);
        writer.Write(value.Length);
        writer.Write(utf8);
    }

    private static string ReadMemoryPackString(byte[] bytes, ref int offset)
    {
        int length = ReadInt32(bytes, ref offset);
        if (length == -1)
            return null;
        if (length == 0)
            return string.Empty;

        if (length > 0)
        {
            // UTF-16（非默认选项时可能出现）：length 为字符数。
            int byteCount = checked(length * 2);
            if (byteCount < 0 || byteCount > bytes.Length - offset)
                throw new InvalidDataException("MemoryPack UTF-16 字符串超出文件范围");

            string utf16 = Encoding.Unicode.GetString(bytes, offset, byteCount);
            offset += byteCount;
            return utf16;
        }

        int utf8Length = ~length;
        int utf16Length = ReadInt32(bytes, ref offset);
        if (utf8Length < 0 || utf8Length > bytes.Length - offset)
            throw new InvalidDataException("MemoryPack UTF-8 字符串超出文件范围");

        string result = Encoding.UTF8.GetString(bytes, offset, utf8Length);
        offset += utf8Length;
        _ = utf16Length;
        return result;
    }

    private static byte ReadByte(byte[] bytes, ref int offset)
    {
        if (offset >= bytes.Length)
            throw new InvalidDataException("MemoryPack 数据不完整");

        return bytes[offset++];
    }

    private static int ReadInt32(byte[] bytes, ref int offset)
    {
        if (offset > bytes.Length - sizeof(int))
            throw new InvalidDataException("MemoryPack Int32 数据不完整");

        int value = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset, sizeof(int)));
        offset += sizeof(int);
        return value;
    }

    /// <summary>
    /// 读取旧版借用 SingleFileSaveDataV2 / GeneralSaveStateV5 存储的映射文件，
    /// 仅用于兼容已有的 custom_traits.sav / custom_encounters.sav。
    /// </summary>
    public static bool TryReadLegacyGameSaveMapping(
        byte[] bytes,
        int maxNumericId,
        out Dictionary<string, int> mapping)
    {
        mapping = new Dictionary<string, int>(StringComparer.Ordinal);
        if (bytes == null || bytes.Length == 0)
            return true;

        var il2cppBytes = new Il2CppStructArray<byte>(bytes.Length);
        for (int i = 0; i < bytes.Length; i++)
            il2cppBytes[i] = bytes[i];

        var span = new Il2CppSystem.ReadOnlySpan<byte>(il2cppBytes);
        SingleFileSaveDataV2 save =
            MemoryPack.MemoryPackSerializer.Deserialize<SingleFileSaveDataV2>(
                span, _qI._GOb);

        GeneralSaveStateV5 general = save?.GeneralSaveState;
        Il2CppDictionary values = general?.StoryChoiceToResult;
        if (values == null)
            return true;

        int count = values.Count;
        var keys = new Il2CppStringArray(count);
        values.Keys.CopyTo(keys, 0);

        for (int i = 0; i < count; i++)
        {
            string key = keys[i];
            if (!CustomIdUtil.IsValid(key, out _))
                continue;

            if (!values.TryGetValue(key, out string value))
                continue;

            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture,
                    out int numericId) ||
                numericId <= 0 || numericId > maxNumericId)
                continue;

            mapping[key] = numericId;
        }

        return true;
    }

    public static void WriteAtomic(string path, string tempPath, byte[] bytes)
    {
        File.WriteAllBytes(tempPath, bytes);
        File.Move(tempPath, path, true);
    }
}
