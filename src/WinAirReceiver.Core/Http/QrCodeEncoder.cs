// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text;

namespace WinAirReceiver.Http;

public sealed class QrCodeMatrix
{
    private readonly bool[,] modules;

    internal QrCodeMatrix(int version, bool[,] modules)
    {
        Version = version;
        Size = modules.GetLength(0);
        this.modules = modules;
    }

    public int Version { get; }

    public int Size { get; }

    public bool GetModule(int x, int y)
    {
        if ((uint)x >= (uint)Size || (uint)y >= (uint)Size)
        {
            throw new ArgumentOutOfRangeException(x < 0 || x >= Size ? nameof(x) : nameof(y));
        }

        return modules[y, x];
    }

    public string ToSvgString(int borderModules = 3)
    {
        if (borderModules < 0 || borderModules > 16)
        {
            throw new ArgumentOutOfRangeException(nameof(borderModules));
        }

        var viewSize = Size + (borderModules * 2);
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {viewSize} {viewSize}\" shape-rendering=\"crispEdges\">");
        sb.Append(CultureInfo.InvariantCulture, $"<rect width=\"{viewSize}\" height=\"{viewSize}\" fill=\"#ffffff\"/>");
        sb.Append("<path fill=\"#000000\" d=\"");
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                if (modules[y, x])
                {
                    sb.Append(CultureInfo.InvariantCulture, $"M{x + borderModules},{y + borderModules}h1v1h-1z");
                }
            }
        }

        sb.Append("\"/></svg>");
        return sb.ToString();
    }
}

/// <summary>
/// Zero-dependency ISO/IEC 18004 QR Code encoder supporting UTF-8 byte mode up to 134 bytes (Versions 1-6).
/// </summary>
public static class QrCodeEncoder
{
    public const int MaxPayloadBytes = 134;

    private readonly record struct VersionSpec(
        int Version,
        int EccFormatBits,
        int Blocks,
        int DataCodewordsPerBlock,
        int EccCodewordsPerBlock)
    {
        public int Size => 17 + (4 * Version);

        public int TotalDataCodewords => Blocks * DataCodewordsPerBlock;

        public int MaxByteLength => TotalDataCodewords - 2;
    }

    // Versions 1-6 at ECC Level M (00), falling back to Version 6 ECC Level L (01) for 107..134 bytes.
    private static readonly VersionSpec[] Specs =
    [
        new(1, 0b00, 1, 16, 10),
        new(2, 0b00, 1, 28, 16),
        new(3, 0b00, 1, 44, 26),
        new(4, 0b00, 2, 32, 18),
        new(5, 0b00, 2, 43, 24),
        new(6, 0b00, 4, 27, 16),
        new(6, 0b01, 2, 68, 18)
    ];

    public static QrCodeMatrix Encode(string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);
        var payload = Encoding.UTF8.GetBytes(text);
        if (payload.Length > MaxPayloadBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(text), $"QR payload exceeds {MaxPayloadBytes} UTF-8 bytes.");
        }

        var spec = SelectSpec(payload.Length);
        var dataCodewords = BuildDataCodewords(payload, spec.TotalDataCodewords);
        var allCodewords = AppendErrorCorrectionAndInterleave(dataCodewords, spec);

        var size = spec.Size;
        var baseModules = new bool[size, size];
        var isFunction = new bool[size, size];
        DrawFunctionPatterns(spec, baseModules, isFunction);
        DrawCodewords(allCodewords, baseModules, isFunction);

        bool[,]? bestModules = null;
        var bestPenalty = int.MaxValue;
        for (var mask = 0; mask < 8; mask++)
        {
            var candidate = (bool[,])baseModules.Clone();
            ApplyMask(candidate, isFunction, mask);
            DrawFormatBits(spec.EccFormatBits, mask, candidate, isFunction: null);
            var penalty = ComputePenaltyScore(candidate);
            if (penalty < bestPenalty)
            {
                bestPenalty = penalty;
                bestModules = candidate;
            }
        }

        return new QrCodeMatrix(spec.Version, bestModules!);
    }

    private static VersionSpec SelectSpec(int byteLength)
    {
        foreach (var spec in Specs)
        {
            if (byteLength <= spec.MaxByteLength)
            {
                return spec;
            }
        }

        throw new ArgumentOutOfRangeException(nameof(byteLength));
    }

    private static byte[] BuildDataCodewords(byte[] payload, int totalDataCodewords)
    {
        var capacityBits = totalDataCodewords * 8;
        var bits = new List<bool>(capacityBits);
        AppendBits(bits, 0b0100, 4);
        AppendBits(bits, payload.Length, 8);
        foreach (var b in payload)
        {
            AppendBits(bits, b, 8);
        }

        var terminatorCount = Math.Min(4, capacityBits - bits.Count);
        AppendBits(bits, 0, terminatorCount);
        var padZeroBits = (8 - (bits.Count % 8)) % 8;
        AppendBits(bits, 0, padZeroBits);

        var codewords = new byte[totalDataCodewords];
        var byteCount = bits.Count / 8;
        for (var i = 0; i < byteCount; i++)
        {
            byte value = 0;
            for (var bit = 0; bit < 8; bit++)
            {
                value = (byte)((value << 1) | (bits[(i * 8) + bit] ? 1 : 0));
            }

            codewords[i] = value;
        }

        for (var i = byteCount; i < totalDataCodewords; i++)
        {
            codewords[i] = ((i - byteCount) & 1) == 0 ? (byte)0xEC : (byte)0x11;
        }

        return codewords;
    }

    private static void AppendBits(List<bool> bits, int value, int bitCount)
    {
        for (var i = bitCount - 1; i >= 0; i--)
        {
            bits.Add(((value >> i) & 1) != 0);
        }
    }

    private static byte[] AppendErrorCorrectionAndInterleave(byte[] dataCodewords, VersionSpec spec)
    {
        var divisor = CreateReedSolomonDivisor(spec.EccCodewordsPerBlock);
        var dataBlocks = new byte[spec.Blocks][];
        var eccBlocks = new byte[spec.Blocks][];
        for (var block = 0; block < spec.Blocks; block++)
        {
            var blockData = new byte[spec.DataCodewordsPerBlock];
            Array.Copy(dataCodewords, block * spec.DataCodewordsPerBlock, blockData, 0, spec.DataCodewordsPerBlock);
            dataBlocks[block] = blockData;
            eccBlocks[block] = ComputeReedSolomonRemainder(blockData, divisor);
        }

        var result = new byte[spec.Blocks * (spec.DataCodewordsPerBlock + spec.EccCodewordsPerBlock)];
        var offset = 0;
        for (var i = 0; i < spec.DataCodewordsPerBlock; i++)
        {
            for (var block = 0; block < spec.Blocks; block++)
            {
                result[offset++] = dataBlocks[block][i];
            }
        }

        for (var i = 0; i < spec.EccCodewordsPerBlock; i++)
        {
            for (var block = 0; block < spec.Blocks; block++)
            {
                result[offset++] = eccBlocks[block][i];
            }
        }

        return result;
    }

    private static byte[] CreateReedSolomonDivisor(int degree)
    {
        var divisor = new byte[degree];
        divisor[degree - 1] = 1;
        byte root = 1;
        for (var i = 0; i < degree; i++)
        {
            for (var j = 0; j < degree; j++)
            {
                divisor[j] = GfMultiply(divisor[j], root);
                if (j + 1 < degree)
                {
                    divisor[j] ^= divisor[j + 1];
                }
            }

            root = GfMultiply(root, 0x02);
        }

        return divisor;
    }

    private static byte[] ComputeReedSolomonRemainder(ReadOnlySpan<byte> data, byte[] divisor)
    {
        var remainder = new byte[divisor.Length];
        foreach (var current in data)
        {
            var factor = (byte)(current ^ remainder[0]);
            Array.Copy(remainder, 1, remainder, 0, remainder.Length - 1);
            remainder[^1] = 0;
            for (var i = 0; i < remainder.Length; i++)
            {
                remainder[i] ^= GfMultiply(divisor[i], factor);
            }
        }

        return remainder;
    }

    private static byte GfMultiply(byte x, byte y)
    {
        var z = 0;
        for (var i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }

        return (byte)z;
    }

    private static void DrawFunctionPatterns(VersionSpec spec, bool[,] modules, bool[,] isFunction)
    {
        var size = spec.Size;
        for (var i = 0; i < size; i++)
        {
            SetFunctionModule(modules, isFunction, 6, i, (i & 1) == 0);
            SetFunctionModule(modules, isFunction, i, 6, (i & 1) == 0);
        }

        DrawFinderPattern(modules, isFunction, 3, 3);
        DrawFinderPattern(modules, isFunction, size - 4, 3);
        DrawFinderPattern(modules, isFunction, 3, size - 4);

        if (spec.Version >= 2)
        {
            DrawAlignmentPattern(modules, isFunction, size - 7, size - 7);
        }

        DrawFormatBits(spec.EccFormatBits, mask: 0, modules, isFunction);
    }

    private static void DrawFinderPattern(bool[,] modules, bool[,] isFunction, int centerX, int centerY)
    {
        var size = modules.GetLength(0);
        for (var dy = -4; dy <= 4; dy++)
        {
            for (var dx = -4; dx <= 4; dx++)
            {
                var x = centerX + dx;
                var y = centerY + dy;
                if ((uint)x < (uint)size && (uint)y < (uint)size)
                {
                    var distance = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    SetFunctionModule(modules, isFunction, x, y, distance is not (2 or 4));
                }
            }
        }
    }

    private static void DrawAlignmentPattern(bool[,] modules, bool[,] isFunction, int centerX, int centerY)
    {
        for (var dy = -2; dy <= 2; dy++)
        {
            for (var dx = -2; dx <= 2; dx++)
            {
                var distance = Math.Max(Math.Abs(dx), Math.Abs(dy));
                SetFunctionModule(modules, isFunction, centerX + dx, centerY + dy, distance != 1);
            }
        }
    }

    private static void DrawFormatBits(int eccFormatBits, int mask, bool[,] modules, bool[,]? isFunction)
    {
        var size = modules.GetLength(0);
        var data = (eccFormatBits << 3) | mask;
        var remainder = data;
        for (var i = 0; i < 10; i++)
        {
            remainder = (remainder << 1) ^ ((remainder >> 9) * 0x537);
        }

        var bits = ((data << 10) | remainder) ^ 0x5412;
        for (var i = 0; i <= 5; i++)
        {
            SetFormatModule(modules, isFunction, 8, i, GetBit(bits, i));
        }

        SetFormatModule(modules, isFunction, 8, 7, GetBit(bits, 6));
        SetFormatModule(modules, isFunction, 8, 8, GetBit(bits, 7));
        SetFormatModule(modules, isFunction, 7, 8, GetBit(bits, 8));
        for (var i = 9; i < 15; i++)
        {
            SetFormatModule(modules, isFunction, 14 - i, 8, GetBit(bits, i));
        }

        for (var i = 0; i < 8; i++)
        {
            SetFormatModule(modules, isFunction, size - 1 - i, 8, GetBit(bits, i));
        }

        for (var i = 8; i < 15; i++)
        {
            SetFormatModule(modules, isFunction, 8, size - 15 + i, GetBit(bits, i));
        }

        SetFormatModule(modules, isFunction, 8, size - 8, dark: true);
    }

    private static void SetFunctionModule(bool[,] modules, bool[,] isFunction, int x, int y, bool dark)
    {
        modules[y, x] = dark;
        isFunction[y, x] = true;
    }

    private static void SetFormatModule(bool[,] modules, bool[,]? isFunction, int x, int y, bool dark)
    {
        modules[y, x] = dark;
        if (isFunction is not null)
        {
            isFunction[y, x] = true;
        }
    }

    private static bool GetBit(int value, int bitIndex) => ((value >> bitIndex) & 1) != 0;

    private static void DrawCodewords(byte[] codewords, bool[,] modules, bool[,] isFunction)
    {
        var size = modules.GetLength(0);
        var bitIndex = 0;
        var totalBits = codewords.Length * 8;
        for (var right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6)
            {
                right--;
            }

            var upward = ((right + 1) & 2) == 0;
            for (var vert = 0; vert < size; vert++)
            {
                var y = upward ? size - 1 - vert : vert;
                for (var j = 0; j < 2; j++)
                {
                    var x = right - j;
                    if (!isFunction[y, x])
                    {
                        var dark = bitIndex < totalBits
                            && ((codewords[bitIndex >> 3] >> (7 - (bitIndex & 7))) & 1) != 0;
                        modules[y, x] = dark;
                        bitIndex++;
                    }
                }
            }
        }
    }

    private static void ApplyMask(bool[,] modules, bool[,] isFunction, int mask)
    {
        var size = modules.GetLength(0);
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                if (!isFunction[y, x] && ShouldInvert(mask, x, y))
                {
                    modules[y, x] = !modules[y, x];
                }
            }
        }
    }

    private static bool ShouldInvert(int mask, int x, int y) => mask switch
    {
        0 => ((x + y) & 1) == 0,
        1 => (y & 1) == 0,
        2 => x % 3 == 0,
        3 => (x + y) % 3 == 0,
        4 => (((y / 2) + (x / 3)) & 1) == 0,
        5 => ((x * y) % 2) + ((x * y) % 3) == 0,
        6 => ((((x * y) % 2) + ((x * y) % 3)) & 1) == 0,
        7 => ((((x + y) % 2) + ((x * y) % 3)) & 1) == 0,
        _ => false
    };

    private static int ComputePenaltyScore(bool[,] modules)
    {
        var size = modules.GetLength(0);
        var penalty = 0;

        for (var y = 0; y < size; y++)
        {
            var runColor = modules[y, 0];
            var runLength = 1;
            for (var x = 1; x < size; x++)
            {
                if (modules[y, x] == runColor)
                {
                    runLength++;
                    if (runLength == 5)
                    {
                        penalty += 3;
                    }
                    else if (runLength > 5)
                    {
                        penalty++;
                    }
                }
                else
                {
                    runColor = modules[y, x];
                    runLength = 1;
                }
            }
        }

        for (var x = 0; x < size; x++)
        {
            var runColor = modules[0, x];
            var runLength = 1;
            for (var y = 1; y < size; y++)
            {
                if (modules[y, x] == runColor)
                {
                    runLength++;
                    if (runLength == 5)
                    {
                        penalty += 3;
                    }
                    else if (runLength > 5)
                    {
                        penalty++;
                    }
                }
                else
                {
                    runColor = modules[y, x];
                    runLength = 1;
                }
            }
        }

        for (var y = 0; y < size - 1; y++)
        {
            for (var x = 0; x < size - 1; x++)
            {
                var c = modules[y, x];
                if (c == modules[y, x + 1] && c == modules[y + 1, x] && c == modules[y + 1, x + 1])
                {
                    penalty += 3;
                }
            }
        }

        var darkCount = 0;
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                if (modules[y, x])
                {
                    darkCount++;
                }
            }
        }

        var total = size * size;
        var fivePercentSteps = (Math.Abs((darkCount * 20) - (total * 10)) + total - 1) / total;
        penalty += fivePercentSteps * 10;
        return penalty;
    }
}
