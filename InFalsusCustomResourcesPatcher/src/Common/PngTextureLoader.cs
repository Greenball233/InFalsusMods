using System;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace InFalsusCustomResourcesPatcher.Common;

/// <summary>
/// 不依赖 UnityEngine.ImageConversion 的 PNG 贴图加载器。
/// 自行将 PNG 解码为 RGBA32，再通过 Texture2D.SetPixels32 上传。
///
/// 支持：
/// - 位深 1/2/4/8/16；
/// - 非隔行；
/// - 颜色类型 0/2/3/4/6（灰度、RGB、索引、灰度+Alpha、RGBA）；
/// - tRNS 透明（灰度色键、RGB 色键、调色板 Alpha）。
///
/// 注意：<see cref="TryLoad"/> / <see cref="CreateTexture"/> 会创建 Unity 对象，
/// 必须在主线程调用；<see cref="TryDecode"/> 是纯托管代码，可以在后台线程调用。
/// </summary>
public static class PngTextureLoader
{
    private const int MaxDimension = 16384;
    private const long MaxPixels = 67_108_864; // 8192 * 8192，兼容 6500x8186 立绘输入

    private static readonly byte[] Signature = { 137, 80, 78, 71, 13, 10, 26, 10 };

    /// <summary>解码后的图片，像素为自上而下的 RGBA32。</summary>
    public sealed class Image
    {
        public int Width { get; }
        public int Height { get; }
        public byte[] Rgba { get; }

        internal Image(int width, int height, byte[] rgba)
        {
            Width = width;
            Height = height;
            Rgba = rgba;
        }
    }

    /// <summary>
    /// 从文件加载 PNG 并创建 Texture2D。必须在主线程调用。
    /// </summary>
    public static bool TryLoad(string path, out Texture2D texture, out string error)
    {
        texture = null;
        error = null;

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception e)
        {
            error = $"读取文件失败: {e.Message}";
            return false;
        }

        if (!TryDecode(bytes, out Image image, out error))
            return false;

        try
        {
            texture = CreateTexture(image, Path.GetFileNameWithoutExtension(path));
            return true;
        }
        catch (Exception e)
        {
            error = $"创建 Texture2D 失败: {e.Message}";
            return false;
        }
    }

    /// <summary>
    /// 从文件加载 PNG 并创建 Texture2D。失败返回 null。必须在主线程调用。
    /// </summary>
    public static Texture2D Load(string path, out string error)
    {
        TryLoad(path, out Texture2D texture, out error);
        return texture;
    }

    /// <summary>
    /// 把解码后的 RGBA32 图片转换为 Texture2D。必须在主线程调用。
    /// </summary>
    public static Texture2D CreateTexture(Image image, string name = null)
    {
        if (image == null)
            throw new ArgumentNullException(nameof(image));

        int pixelCount = checked(image.Width * image.Height);
        var colors = new Il2CppStructArray<Color32>(pixelCount);

        // Color32 的布局就是 r,g,b,a 四个字节，直接按字节拷贝。
        // PNG 是自上而下，Unity 纹理是自下而上，所以逐行翻转。
        Span<byte> destination = MemoryMarshal.AsBytes(colors.AsSpan());
        ReadOnlySpan<byte> source = image.Rgba;
        int stride = image.Width * 4;
        for (int y = 0; y < image.Height; y++)
        {
            source.Slice((image.Height - 1 - y) * stride, stride)
                .CopyTo(destination.Slice(y * stride, stride));
        }

        var texture = new Texture2D(image.Width, image.Height, TextureFormat.RGBA32, false, false)
        {
            name = string.IsNullOrEmpty(name) ? "CustomTexture" : name,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };

        texture.SetPixels32(colors);
        texture.Apply(false, false);
        return texture;
    }

    /// <summary>
    /// 只解码 PNG，不创建 Unity 对象。可以在后台线程调用。
    /// </summary>
    public static bool TryDecode(byte[] bytes, out Image image, out string error)
    {
        image = null;
        error = null;

        try
        {
            image = Decode(bytes, out error);
            return image != null;
        }
        catch (Exception e)
        {
            error = e.Message;
            return false;
        }
    }

    private static Image Decode(byte[] bytes, out string error)
    {
        error = null;

        if (bytes == null || bytes.Length < Signature.Length ||
            !bytes.AsSpan(0, Signature.Length).SequenceEqual(Signature))
        {
            error = "不是 PNG 文件";
            return null;
        }

        int width = 0;
        int height = 0;
        int bitDepth = 0;
        int colorType = -1;
        bool hasHeader = false;
        byte[] palette = null;
        byte[] transparency = null;

        using var idat = new MemoryStream();

        int at = Signature.Length;
        while (at + 12 <= bytes.Length)
        {
            int length = ReadInt32BigEndian(bytes, at);
            if (length < 0 || at + 12L + length > bytes.Length)
            {
                error = "PNG 块长度越界";
                return null;
            }

            string type = Encoding.ASCII.GetString(bytes, at + 4, 4);
            int data = at + 8;

            switch (type)
            {
                case "IHDR":
                    if (length != 13)
                    {
                        error = "IHDR 块长度非法";
                        return null;
                    }

                    width = ReadInt32BigEndian(bytes, data);
                    height = ReadInt32BigEndian(bytes, data + 4);
                    bitDepth = bytes[data + 8];
                    colorType = bytes[data + 9];
                    int compression = bytes[data + 10];
                    int filter = bytes[data + 11];
                    int interlace = bytes[data + 12];

                    if (width <= 0 || height <= 0)
                    {
                        error = $"PNG 尺寸非法: {width}x{height}";
                        return null;
                    }

                    if (width > MaxDimension || height > MaxDimension ||
                        (long)width * height > MaxPixels)
                    {
                        error = $"PNG 尺寸过大: {width}x{height}";
                        return null;
                    }

                    if (compression != 0 || filter != 0)
                    {
                        error = "PNG 压缩/过滤方式非法";
                        return null;
                    }

                    if (interlace != 0)
                    {
                        error = "暂不支持隔行 PNG";
                        return null;
                    }

                    if (colorType != 0 && colorType != 2 && colorType != 3 &&
                        colorType != 4 && colorType != 6)
                    {
                        error = $"不支持的 PNG 颜色类型: {colorType}";
                        return null;
                    }

                    bool validDepth = colorType switch
                    {
                        0 => bitDepth is 1 or 2 or 4 or 8 or 16,
                        3 => bitDepth is 1 or 2 or 4 or 8,
                        _ => bitDepth is 8 or 16
                    };

                    if (!validDepth)
                    {
                        error = $"颜色类型 {colorType} 不支持 {bitDepth} bit";
                        return null;
                    }

                    hasHeader = true;
                    break;

                case "PLTE":
                    if (length <= 0 || length % 3 != 0 || length > 768)
                    {
                        error = "PLTE 块长度非法";
                        return null;
                    }

                    palette = new byte[length];
                    Buffer.BlockCopy(bytes, data, palette, 0, length);
                    break;

                case "tRNS":
                    transparency = new byte[length];
                    Buffer.BlockCopy(bytes, data, transparency, 0, length);
                    break;

                case "IDAT":
                    idat.Write(bytes, data, length);
                    break;
            }

            if (type == "IEND")
                break;

            at = data + length + 4;
        }

        if (!hasHeader)
        {
            error = "PNG 缺少 IHDR";
            return null;
        }

        if (idat.Length == 0)
        {
            error = "PNG 缺少 IDAT";
            return null;
        }

        if (colorType == 3 && palette == null)
        {
            error = "索引 PNG 缺少 PLTE";
            return null;
        }

        int channels = colorType switch
        {
            0 => 1,
            2 => 3,
            3 => 1,
            4 => 2,
            _ => 4
        };

        int bitsPerPixel = checked(channels * bitDepth);
        int bytesPerPixel = Math.Max(1, bitsPerPixel / 8);
        int stride = (checked(width * bitsPerPixel) + 7) / 8;
        long rawLengthLong = ((long)stride + 1) * height;
        if (rawLengthLong > int.MaxValue)
        {
            error = "PNG 数据过大";
            return null;
        }

        int rawLength = (int)rawLengthLong;
        byte[] compressed = idat.ToArray();

        // zlib: 2 字节头 + deflate 数据 + 4 字节 Adler32。
        if (compressed.Length < 6)
        {
            error = "PNG IDAT 数据不完整";
            return null;
        }

        byte[] raw = new byte[rawLength];
        try
        {
            using var zlib = new MemoryStream(compressed, 2, compressed.Length - 6, false);
            using var deflate = new DeflateStream(zlib, CompressionMode.Decompress);

            int read = 0;
            while (read < raw.Length)
            {
                int count = deflate.Read(raw, read, raw.Length - read);
                if (count <= 0)
                    break;
                read += count;
            }

            if (read != raw.Length)
            {
                error = "PNG 解压数据不完整";
                return null;
            }
        }
        catch (Exception e)
        {
            error = $"PNG 解压失败: {e.Message}";
            return null;
        }

        byte[] pixels;
        try
        {
            pixels = Unfilter(raw, height, bytesPerPixel, stride);
        }
        catch (Exception e)
        {
            error = $"PNG 行过滤解析失败: {e.Message}";
            return null;
        }

        byte[] rgba;
        try
        {
            rgba = ToRgba(pixels, width, height, bitDepth, colorType, channels,
                palette, transparency, out error);
        }
        catch (Exception e)
        {
            error = $"PNG 像素转换失败: {e.Message}";
            return null;
        }

        if (rgba == null)
            return null;

        return new Image(width, height, rgba);
    }

    private static byte[] Unfilter(byte[] raw, int height, int bytesPerPixel, int stride)
    {
        byte[] output = new byte[stride * height];
        int at = 0;

        for (int y = 0; y < height; y++)
        {
            int filter = raw[at++];
            int row = y * stride;
            int previous = row - stride;

            switch (filter)
            {
                case 0: // None
                    Buffer.BlockCopy(raw, at, output, row, stride);
                    break;

                case 1: // Sub
                    for (int x = 0; x < stride; x++)
                    {
                        int left = x >= bytesPerPixel ? output[row + x - bytesPerPixel] : 0;
                        output[row + x] = (byte)(raw[at + x] + left);
                    }

                    break;

                case 2: // Up
                    for (int x = 0; x < stride; x++)
                    {
                        int up = y > 0 ? output[previous + x] : 0;
                        output[row + x] = (byte)(raw[at + x] + up);
                    }

                    break;

                case 3: // Average
                    for (int x = 0; x < stride; x++)
                    {
                        int left = x >= bytesPerPixel ? output[row + x - bytesPerPixel] : 0;
                        int up = y > 0 ? output[previous + x] : 0;
                        output[row + x] = (byte)(raw[at + x] + ((left + up) >> 1));
                    }

                    break;

                case 4: // Paeth
                    for (int x = 0; x < stride; x++)
                    {
                        int left = x >= bytesPerPixel ? output[row + x - bytesPerPixel] : 0;
                        int up = y > 0 ? output[previous + x] : 0;
                        int upLeft = y > 0 && x >= bytesPerPixel ? output[previous + x - bytesPerPixel] : 0;
                        output[row + x] = (byte)(raw[at + x] + Paeth(left, up, upLeft));
                    }

                    break;

                default:
                    throw new InvalidDataException($"第 {y} 行的过滤器 {filter} 非法");
            }

            at += stride;
        }

        return output;
    }

    private static int Paeth(int left, int up, int upLeft)
    {
        int estimate = left + up - upLeft;
        int distanceLeft = Math.Abs(estimate - left);
        int distanceUp = Math.Abs(estimate - up);
        int distanceUpLeft = Math.Abs(estimate - upLeft);

        if (distanceLeft <= distanceUp && distanceLeft <= distanceUpLeft)
            return left;
        if (distanceUp <= distanceUpLeft)
            return up;
        return upLeft;
    }

    private static byte[] ToRgba(byte[] pixels, int width, int height, int bitDepth, int colorType,
        int channels, byte[] palette, byte[] transparency, out string error)
    {
        error = null;

        int pixelCount = checked(width * height);
        byte[] rgba = new byte[checked(pixelCount * 4)];

        int maxSample = (1 << bitDepth) - 1;
        int rowBytes = (checked(width * channels * bitDepth) + 7) / 8;

        int SampleAt(int x, int y, int channel)
        {
            int row = y * rowBytes;

            if (bitDepth == 8)
                return pixels[row + x * channels + channel];

            if (bitDepth == 16)
            {
                int offset = row + (x * channels + channel) * 2;
                return (pixels[offset] << 8) | pixels[offset + 1];
            }

            // 1/2/4 bit 只可能是单通道（灰度或索引色）。
            int bit = x * bitDepth;
            int value = pixels[row + (bit >> 3)];
            int shift = 8 - bitDepth - (bit & 7);
            return (value >> shift) & maxSample;
        }

        byte Scale(int sample)
        {
            if (bitDepth == 8)
                return (byte)sample;
            if (bitDepth == 16)
                return (byte)(sample >> 8);
            return (byte)(sample * 255 / maxSample);
        }

        switch (colorType)
        {
            case 6: // RGBA
                if (bitDepth == 8)
                {
                    Buffer.BlockCopy(pixels, 0, rgba, 0, rgba.Length);
                    break;
                }

                for (int i = 0; i < pixelCount; i++)
                {
                    int x = i % width;
                    int y = i / width;
                    int destination = i * 4;

                    rgba[destination] = Scale(SampleAt(x, y, 0));
                    rgba[destination + 1] = Scale(SampleAt(x, y, 1));
                    rgba[destination + 2] = Scale(SampleAt(x, y, 2));
                    rgba[destination + 3] = Scale(SampleAt(x, y, 3));
                }

                break;

            case 2: // RGB
            {
                bool hasKey = transparency != null && transparency.Length >= 6;
                int keyR = hasKey ? (transparency[0] << 8) | transparency[1] : -1;
                int keyG = hasKey ? (transparency[2] << 8) | transparency[3] : -1;
                int keyB = hasKey ? (transparency[4] << 8) | transparency[5] : -1;

                for (int i = 0; i < pixelCount; i++)
                {
                    int x = i % width;
                    int y = i / width;
                    int destination = i * 4;
                    int r = SampleAt(x, y, 0);
                    int g = SampleAt(x, y, 1);
                    int b = SampleAt(x, y, 2);

                    rgba[destination] = Scale(r);
                    rgba[destination + 1] = Scale(g);
                    rgba[destination + 2] = Scale(b);
                    rgba[destination + 3] = hasKey && r == keyR && g == keyG && b == keyB
                        ? (byte)0
                        : (byte)255;
                }

                break;
            }

            case 0: // 灰度
            {
                bool hasKey = transparency != null && transparency.Length >= 2;
                int key = hasKey ? (transparency[0] << 8) | transparency[1] : -1;

                for (int i = 0; i < pixelCount; i++)
                {
                    int x = i % width;
                    int y = i / width;
                    int destination = i * 4;
                    int sample = SampleAt(x, y, 0);
                    byte value = Scale(sample);

                    rgba[destination] = value;
                    rgba[destination + 1] = value;
                    rgba[destination + 2] = value;
                    rgba[destination + 3] = hasKey && sample == key ? (byte)0 : (byte)255;
                }

                break;
            }

            case 4: // 灰度 + Alpha
                for (int i = 0; i < pixelCount; i++)
                {
                    int x = i % width;
                    int y = i / width;
                    int destination = i * 4;
                    byte value = Scale(SampleAt(x, y, 0));

                    rgba[destination] = value;
                    rgba[destination + 1] = value;
                    rgba[destination + 2] = value;
                    rgba[destination + 3] = Scale(SampleAt(x, y, 1));
                }

                break;

            case 3: // 索引色
            {
                int entries = palette.Length / 3;
                int alphaEntries = transparency?.Length ?? 0;

                for (int i = 0; i < pixelCount; i++)
                {
                    int x = i % width;
                    int y = i / width;
                    int index = SampleAt(x, y, 0);

                    if (index >= entries)
                    {
                        error = $"调色板索引 {index} 越界（共 {entries} 项）";
                        return null;
                    }

                    int source = index * 3;
                    int destination = i * 4;

                    rgba[destination] = palette[source];
                    rgba[destination + 1] = palette[source + 1];
                    rgba[destination + 2] = palette[source + 2];
                    rgba[destination + 3] = index < alphaEntries ? transparency[index] : (byte)255;
                }

                break;
            }
        }

        return rgba;
    }

    private static int ReadInt32BigEndian(byte[] bytes, int at)
    {
        return (bytes[at] << 24) | (bytes[at + 1] << 16) | (bytes[at + 2] << 8) | bytes[at + 3];
    }
}
