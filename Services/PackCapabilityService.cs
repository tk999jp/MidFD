using System.Globalization;
using MidFD.Models;

namespace MidFD.Services;

public static class PackCapabilityService
{
    public static bool SupportsCompressionLevel(bool sevenZipCliAvailable, PackArchiveFormat format)
        => sevenZipCliAvailable && (format is PackArchiveFormat.Zip
            or PackArchiveFormat.SevenZip
            or PackArchiveFormat.GZip
            or PackArchiveFormat.BZip2
            or PackArchiveFormat.Xz);

    public static bool SupportsSplit(bool sevenZipCliAvailable, PackArchiveFormat format)
        => sevenZipCliAvailable && (format is PackArchiveFormat.Zip
            or PackArchiveFormat.SevenZip
            or PackArchiveFormat.Tar
            or PackArchiveFormat.GZip
            or PackArchiveFormat.BZip2
            or PackArchiveFormat.Xz
            or PackArchiveFormat.Wim);

    public static bool IsValidSplitSize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        string normalized = value.Trim().ToLowerInvariant().Replace(" ", string.Empty, StringComparison.Ordinal);
        string unit;
        string numberPart;
        if (normalized.EndsWith("kb", StringComparison.Ordinal)
            || normalized.EndsWith("mb", StringComparison.Ordinal)
            || normalized.EndsWith("gb", StringComparison.Ordinal))
        {
            unit = normalized[^2] switch { 'k' => "k", 'm' => "m", _ => "g" };
            numberPart = normalized[..^2];
        }
        else if (normalized.Length > 0 && "bkmg".Contains(normalized[^1]))
        {
            unit = normalized[^1].ToString();
            numberPart = normalized[..^1];
        }
        else
        {
            unit = "m";
            numberPart = normalized;
        }

        if (!ulong.TryParse(numberPart, NumberStyles.None, CultureInfo.InvariantCulture, out ulong amount) || amount == 0)
        {
            return false;
        }
        ulong multiplier = unit switch
        {
            "k" => 1024UL,
            "m" => 1024UL * 1024,
            "g" => 1024UL * 1024 * 1024,
            _ => 1UL
        };
        return amount <= (ulong)long.MaxValue / multiplier;
    }

    public static void ValidateCliOptions(PackRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!SupportsCompressionLevel(true, request.Format)
            && request.CompressionLevel != PackCompressionLevel.Normal)
        {
            throw new InvalidOperationException($"{request.Format}では圧縮率を指定できません。");
        }
        if (!SupportsSplit(true, request.Format) && !string.IsNullOrWhiteSpace(request.SplitSize))
        {
            throw new InvalidOperationException($"{request.Format}では分割出力を指定できません。");
        }
        if (!string.IsNullOrWhiteSpace(request.SplitSize) && !IsValidSplitSize(request.SplitSize))
        {
            throw new InvalidOperationException("分割サイズは0より大きい容量で指定してください。");
        }
    }
}
