using System.Text;
using MidFD.Models;

namespace MidFD.Services;

/// <summary>Windows legacy code pages used by explicit text choices and locale fallback.</summary>
internal static class TextEncodingCatalog
{
    public const int Cp932 = 932;
    public const int Windows1252 = 1252;
    public const int Windows1251 = 1251;
    public const int Gbk = 936;
    public const int Big5 = 950;
    public const int Cp949 = 949;
    public const int Gb18030 = 54936;

    public static int ActiveAnsiCodePage
    {
        get
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(0).CodePage;
        }
    }

    public static Encoding GetCodePage(int codePage, bool strict)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return strict
            ? Encoding.GetEncoding(codePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)
            : Encoding.GetEncoding(codePage);
    }

    public static Encoding Create(ContentSearchEncodingMode mode, bool strict = true)
    {
        // This catalog covers explicit search choices too; Auto remains UTF-8/BOM-only for rg parity.
        return mode switch
        {
            ContentSearchEncodingMode.Auto or ContentSearchEncodingMode.Utf8 => new UTF8Encoding(false, strict),
            ContentSearchEncodingMode.ShiftJis => GetCodePage(Cp932, strict),
            ContentSearchEncodingMode.Utf16Le => new UnicodeEncoding(false, false, strict),
            ContentSearchEncodingMode.Utf16Be => new UnicodeEncoding(true, false, strict),
            ContentSearchEncodingMode.Windows1252 => GetCodePage(Windows1252, strict),
            ContentSearchEncodingMode.Windows1251 => GetCodePage(Windows1251, strict),
            ContentSearchEncodingMode.Gbk => GetCodePage(Gbk, strict),
            ContentSearchEncodingMode.Gb18030 => GetCodePage(Gb18030, strict),
            ContentSearchEncodingMode.Big5 => GetCodePage(Big5, strict),
            ContentSearchEncodingMode.Cp949 => GetCodePage(Cp949, strict),
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
    }

    public static int? GetCodePage(ContentSearchEncodingMode mode)
    {
        return mode switch
        {
            ContentSearchEncodingMode.ShiftJis => Cp932,
            ContentSearchEncodingMode.Windows1252 => Windows1252,
            ContentSearchEncodingMode.Windows1251 => Windows1251,
            ContentSearchEncodingMode.Gbk => Gbk,
            ContentSearchEncodingMode.Gb18030 => Gb18030,
            ContentSearchEncodingMode.Big5 => Big5,
            ContentSearchEncodingMode.Cp949 => Cp949,
            _ => null
        };
    }

    public static string DisplayName(int codePage)
    {
        return codePage switch
        {
            65001 => "UTF-8",
            1200 => "UTF-16 LE",
            1201 => "UTF-16 BE",
            Cp932 => "CP932",
            Windows1252 => "Windows-1252",
            Windows1251 => "Windows-1251",
            Gbk => "GBK",
            Gb18030 => "GB18030",
            Big5 => "Big5",
            Cp949 => "CP949",
            _ => $"Code page {codePage}"
        };
    }
}
