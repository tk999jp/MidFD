using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MidFD.Services;

public enum TextPreviewEncodingOverride
{
    Auto = 0,
    Utf8 = 1,
    ShiftJis = 2,
    Utf16Le = 3,
    Utf16Be = 4,
    Windows1252 = 5,
    Windows1251 = 6,
    Gbk = 7,
    Gb18030 = 8,
    Big5 = 9,
    Cp949 = 10
}

public sealed record TextPreviewContent(string Text, string EncodingLabel);

/// <summary>
/// Text Previewの読込・encoding判定をUIから分離する。
/// RichTextBox/TextBox等の表示surfaceは参照しない。
/// </summary>
public static class TextPreviewContentService
{
    public static Task<TextPreviewContent> LoadAsync(
        string path,
        int maxBytes,
        TextPreviewEncodingOverride encodingOverride,
        CancellationToken token)
    {
        return Task.Run(() => Load(path, maxBytes, encodingOverride, token), token);
    }

    private static TextPreviewContent Load(
        string path,
        int maxBytes,
        TextPreviewEncodingOverride encodingOverride,
        CancellationToken token)
    {
        using var stream = File.OpenRead(path);
        token.ThrowIfCancellationRequested();
        int bytesToRead = (int)Math.Min(stream.Length, maxBytes);
        byte[] buffer = new byte[bytesToRead];
        int readCount = ReadUpTo(stream, buffer, token);
        if (readCount != buffer.Length)
        {
            Array.Resize(ref buffer, readCount);
        }
        token.ThrowIfCancellationRequested();
        bool truncated = stream.Length > maxBytes;

        Encoding encoding;
        string encodingLabel;
        bool strict;
        if (encodingOverride == TextPreviewEncodingOverride.Auto)
        {
            TextPreviewProbeResult detected = PreviewService.AnalyzeTextPreviewSample(stream.Length, maxBytes, buffer);
            encoding = detected.Encoding;
            encodingLabel = GetAutoEncodingLabel(detected);
            strict = true;
        }
        else
        {
            (encoding, encodingLabel) = ResolveManualEncoding(encodingOverride);
            strict = false;
        }

        int offset = GetMatchingBomLength(buffer, readCount, encoding.CodePage);
        int safeLength = GetSafeLength(buffer, offset, readCount, encoding, truncated);
        string text;
        if (strict)
        {
            try { text = encoding.GetString(buffer, offset, safeLength); }
            catch (DecoderFallbackException) when (truncated)
            {
                text = CreateReplacementEncoding(encoding.CodePage).GetString(buffer, offset, safeLength);
            }
        }
        else
        {
            text = encoding.GetString(buffer, offset, safeLength);
        }

        return CreateContent(NormalizeNewlines(text), truncated, encodingLabel);
    }

    internal static string GetAutoEncodingLabel(TextPreviewProbeResult detected)
    {
        if (!detected.IsEncodingAmbiguous)
        {
            return detected.EncodingLabel;
        }

        string[] labels = detected.LegacyEncodingCandidates
            .Select(TextEncodingCatalog.DisplayName)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (labels.Length >= 2)
        {
            return UiText.Format("viewer.encoding.ambiguous", labels[0], labels[1]);
        }
        return UiText.Get("viewer.encoding.ambiguous");
    }

    private static TextPreviewContent CreateContent(string text, bool truncated, string encodingLabel)
    {
        if (truncated)
        {
            text += $"{Environment.NewLine}{Environment.NewLine}{UiText.Get("preview.content.truncated")}";
        }
        return new TextPreviewContent(text, encodingLabel);
    }

    private static string NormalizeNewlines(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }
        text = text.Replace("\r\n", "\n");
        text = text.Replace('\r', '\n');
        return text.Replace("\n", Environment.NewLine);
    }

    private static (Encoding Encoding, string Label) ResolveManualEncoding(TextPreviewEncodingOverride encodingOverride)
    {
        return encodingOverride switch
        {
            TextPreviewEncodingOverride.Utf8 => (new UTF8Encoding(false, false), "UTF-8 (manual)"),
            TextPreviewEncodingOverride.ShiftJis => (TextEncodingCatalog.GetCodePage(TextEncodingCatalog.Cp932, strict: false), "CP932 (manual)"),
            TextPreviewEncodingOverride.Utf16Le => (new UnicodeEncoding(false, false, false), "UTF-16 LE (manual)"),
            TextPreviewEncodingOverride.Utf16Be => (new UnicodeEncoding(true, false, false), "UTF-16 BE (manual)"),
            TextPreviewEncodingOverride.Windows1252 => ManualCodePage(TextEncodingCatalog.Windows1252),
            TextPreviewEncodingOverride.Windows1251 => ManualCodePage(TextEncodingCatalog.Windows1251),
            TextPreviewEncodingOverride.Gbk => ManualCodePage(TextEncodingCatalog.Gbk),
            TextPreviewEncodingOverride.Gb18030 => ManualCodePage(TextEncodingCatalog.Gb18030),
            TextPreviewEncodingOverride.Big5 => ManualCodePage(TextEncodingCatalog.Big5),
            TextPreviewEncodingOverride.Cp949 => ManualCodePage(TextEncodingCatalog.Cp949),
            _ => throw new ArgumentOutOfRangeException(nameof(encodingOverride))
        };
    }

    private static (Encoding Encoding, string Label) ManualCodePage(int codePage)
        => (TextEncodingCatalog.GetCodePage(codePage, strict: false), $"{TextEncodingCatalog.DisplayName(codePage)} (manual)");

    private static Encoding CreateReplacementEncoding(int codePage)
    {
        if (codePage == 65001) return new UTF8Encoding(false, false);
        if (codePage == 1200) return new UnicodeEncoding(false, false, false);
        if (codePage == 1201) return new UnicodeEncoding(true, false, false);
        return TextEncodingCatalog.GetCodePage(codePage, strict: false);
    }

    internal static int GetMatchingBomLength(byte[] buffer, int length, int codePage)
    {
        if (codePage == 65001 && length >= 3 && buffer[0] == 0xEF && buffer[1] == 0xBB && buffer[2] == 0xBF) return 3;
        if (codePage == 1200 && length >= 2 && buffer[0] == 0xFF && buffer[1] == 0xFE) return 2;
        if (codePage == 1201 && length >= 2 && buffer[0] == 0xFE && buffer[1] == 0xFF) return 2;
        return 0;
    }

    private static int GetSafeLength(byte[] buffer, int offset, int length, Encoding encoding, bool truncated)
    {
        int available = Math.Max(0, length - offset);
        if (!truncated) return available;
        if (encoding.CodePage == 65001) return GetSafeUtf8Length(buffer, offset, length);
        if (encoding.CodePage is 1200 or 1201)
        {
            int safe = available - (available % 2);
            if (safe >= 2)
            {
                int index = offset + safe - 2;
                ushort codeUnit = encoding.CodePage == 1201
                    ? (ushort)((buffer[index] << 8) | buffer[index + 1])
                    : (ushort)(buffer[index] | (buffer[index + 1] << 8));
                if (char.IsHighSurrogate((char)codeUnit)) safe -= 2;
            }
            return safe;
        }
        if (encoding.IsSingleByte) return available;

        int maxTail = encoding.CodePage == TextEncodingCatalog.Gb18030 ? 3 : 1;
        Encoding strict = TextEncodingCatalog.GetCodePage(encoding.CodePage, strict: true);
        for (int trim = 0; trim <= Math.Min(maxTail, available); trim++)
        {
            try
            {
                strict.GetString(buffer, offset, available - trim);
                return available - trim;
            }
            catch (DecoderFallbackException) { }
        }
        return available;
    }

    private static int GetSafeUtf8Length(byte[] buffer, int offset, int length)
    {
        int available = Math.Max(0, length - offset);
        if (available <= 0) return 0;
        for (int i = 1; i <= Math.Min(available, 3); i++)
        {
            byte b = buffer[length - i];
            if ((b & 0x80) == 0) return available;
            if ((b & 0xC0) == 0xC0)
            {
                int expected;
                if ((b & 0xE0) == 0xC0) expected = 2;
                else if ((b & 0xF0) == 0xE0) expected = 3;
                else if ((b & 0xF8) == 0xF0) expected = 4;
                else return available;
                return i < expected ? available - i : available;
            }
        }
        return available;
    }

    private static int ReadUpTo(Stream stream, byte[] buffer, CancellationToken token)
    {
        int totalRead = 0;
        while (totalRead < buffer.Length)
        {
            token.ThrowIfCancellationRequested();
            int read = stream.Read(buffer, totalRead, buffer.Length - totalRead);
            if (read == 0) break;
            totalRead += read;
        }
        return totalRead;
    }
}
