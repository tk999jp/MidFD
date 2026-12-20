using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MidFD.Models;

namespace MidFD.Services;

public static class LargeFileLineReaderService
{
    /// <summary>
    /// 表示を速めるため、先頭の数行分だけ素早くインデックスを作成する。
    /// </summary>
    public static async Task ReadFirstLinesQuicklyAsync(
        LargeFilePreviewState state,
        int count,
        CancellationToken token,
        long maxInitialScanBytes = 512 * 1024)
    {
        await Task.Run(() =>
        {
            if (state.LineOffsets.Count > 1) return;
            if (state.LineOffsets.Count == 0) state.LineOffsets.Add(0);

            using var fs = new FileStream(state.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            state.TotalBytes = fs.Length;
            long contentStartOffset = GetContentStartOffset(state.FilePath, state.DetectedEncoding);
            if (state.LineOffsets.Count == 1 && state.LineOffsets[0] == 0 && contentStartOffset > 0)
            {
                state.LineOffsets[0] = contentStartOffset;
            }

            byte[] buffer = new byte[64 * 1024];
            fs.Position = contentStartOffset;
            long currentOffset = contentStartOffset;
            int bytesRead;
            int linesFound = 0;
            long scanLimit = Math.Min(Math.Max(0, maxInitialScanBytes), state.TotalBytes);
            int carry = -1;
            bool pendingCr = false;

            while (linesFound < count && currentOffset < scanLimit && (bytesRead = fs.Read(buffer, 0, buffer.Length)) > 0)
            {
                token.ThrowIfCancellationRequested();
                if (IsUtf16Encoding(state.DetectedEncoding))
                {
                    linesFound += AddUtf16LineOffsets(
                        state.LineOffsets,
                        buffer,
                        bytesRead,
                        currentOffset,
                        state.DetectedEncoding,
                        ref carry,
                        count - linesFound);
                }
                else
                {
                    linesFound += AddSingleByteLineOffsets(
                        state.LineOffsets,
                        buffer,
                        bytesRead,
                        currentOffset,
                        ref pendingCr,
                        count - linesFound);
                }

                currentOffset += bytesRead;
            }

            if (pendingCr && linesFound < count)
            {
                state.LineOffsets.Add(currentOffset);
            }
        }, token);
    }

    private static int ReadFully(FileStream fs, byte[] buffer, int count)
    {
        int totalRead = 0;
        while (totalRead < count)
        {
            int read = fs.Read(buffer, totalRead, count - totalRead);
            if (read <= 0)
            {
                break;
            }

            totalRead += read;
        }

        return totalRead;
    }

    public sealed record LargeFileLineIndexResult(
        IReadOnlyList<long> LineOffsets,
        long TotalBytes);

    public static async Task<LargeFileLineIndexResult> BuildLineIndexOffsetsAsync(
        string filePath,
        CancellationToken token,
        Encoding? encoding = null,
        Action<int>? progressCallback = null)
    {
        return await Task.Run(() =>
        {
            long contentStartOffset = GetContentStartOffset(filePath, encoding);
            var offsets = new List<long> { contentStartOffset };

            using var fs = new FileStream(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite);

            long totalBytes = fs.Length;

            byte[] buffer = new byte[64 * 1024];
            fs.Position = contentStartOffset;
            long currentOffset = contentStartOffset;
            int bytesRead;
            int lastProgress = -1;
            int carry = -1;
            bool pendingCr = false;

            while ((bytesRead = fs.Read(buffer, 0, buffer.Length)) > 0)
            {
                token.ThrowIfCancellationRequested();
                if (IsUtf16Encoding(encoding))
                {
                    AddUtf16LineOffsets(offsets, buffer, bytesRead, currentOffset, encoding!, ref carry);
                }
                else
                {
                    AddSingleByteLineOffsets(offsets, buffer, bytesRead, currentOffset, ref pendingCr);
                }

                currentOffset += bytesRead;

                if (progressCallback != null && totalBytes > 0)
                {
                    int progress = (int)Math.Min(100, (currentOffset * 100L) / totalBytes);
                    if (progress != lastProgress)
                    {
                        lastProgress = progress;
                        progressCallback(progress);
                    }
                }
            }

            if (pendingCr)
            {
                offsets.Add(currentOffset);
            }

            return new LargeFileLineIndexResult(offsets, totalBytes);
        }, token);
    }

    /// <summary>
    /// 互換用。UI表示中の LargeText Viewer 経路では直接使わないこと。
    /// UI表示中は BuildLineIndexOffsetsAsync で local build し、UIスレッドで ReplaceLineOffsets する。
    /// </summary>
    public static async Task BuildLineIndexAsync(LargeFilePreviewState state, CancellationToken token, Action<int>? progressCallback = null)
    {
        var result = await BuildLineIndexOffsetsAsync(state.FilePath, token, state.DetectedEncoding, progressCallback);
        state.ReplaceLineOffsets(result.LineOffsets, result.TotalBytes);
    }

    /// <summary>
    /// 指定された行範囲の内容を読み込む。
    /// </summary>
    public static async Task<List<string>> ReadLinesAsync(
        LargeFilePreviewState state,
        int startLine,
        int count,
        Encoding encoding,
        CancellationToken token,
        int maxLineReadBytes = int.MaxValue,
        bool requireFullLineRead = false)
    {
        return await Task.Run(() =>
        {
            var lines = new List<string>();
            if (state.LineOffsets.Count == 0) return lines;

            int safeStart = Math.Max(0, startLine);
            int safeCount = Math.Max(0, count);
            int endLine = (int)Math.Min((long)safeStart + safeCount, state.LineOffsets.Count);
            using var fs = new FileStream(state.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

            for (int i = safeStart; i < endLine; i++)
            {
                token.ThrowIfCancellationRequested();

                long startOffset = state.LineOffsets[i];
                long nextOffset = (i + 1 < state.LineOffsets.Count) ? state.LineOffsets[i + 1] : state.TotalBytes;
                long lineByteLenLong = nextOffset - startOffset;
                if (!requireFullLineRead && maxLineReadBytes > 0 && lineByteLenLong > maxLineReadBytes) lineByteLenLong = maxLineReadBytes;
                if (lineByteLenLong > int.MaxValue) throw new IOException($"Line byte length exceeds supported allocation limit: {lineByteLenLong}");
                int lineByteLen = (int)lineByteLenLong;
                if (!requireFullLineRead && maxLineReadBytes > 0 && lineByteLen > maxLineReadBytes)
                {
                    lineByteLen = maxLineReadBytes;
                }

                if (lineByteLen <= 0)
                {
                    lines.Add(string.Empty);
                    continue;
                }

                byte[] lineBuf = new byte[lineByteLen];
                fs.Seek(startOffset, SeekOrigin.Begin);
                int bytesRead = ReadFully(fs, lineBuf, lineByteLen);
                if (requireFullLineRead && bytesRead < lineByteLen)
                {
                    throw new IOException(
                        $"元ファイルが保存中に変更されたため保存を中止しました。読み取り予定 {lineByteLen:N0} バイトに対し {bytesRead:N0} バイトしか読み取れませんでした。");
                }
                if (bytesRead < lineBuf.Length)
                {
                    Array.Resize(ref lineBuf, bytesRead);
                }

                // 改行文字（CRLF, LF, CR）を除去して文字列化
                string lineText = encoding.GetString(lineBuf);
                lines.Add(lineText.TrimEnd('\r', '\n'));
            }

            return lines;
        }, token);
    }

    /// <summary>
    /// テキストを検索し、最初に見つかった行と列を返す。
    /// </summary>
    public static async Task<(int Line, int Column, int Length)?> SearchTextAsync(
        LargeFilePreviewState state,
        string query,
        int startLine,
        int startColumn,
        bool backward,
        Encoding encoding,
        CancellationToken token)
    {
        return await Task.Run<(int Line, int Column, int Length)?>(() =>
        {
            if (state.LineOffsets.Count == 0) return null;
            if (string.IsNullOrEmpty(query)) return null;

            using var fs = new FileStream(state.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            
            int current = startLine;
            if (current < 0) current = 0;
            if (current >= state.LineOffsets.Count) current = state.LineOffsets.Count - 1;

            while (current >= 0 && current < state.LineOffsets.Count)
            {
                token.ThrowIfCancellationRequested();

                long offset = state.LineOffsets[current];
                long nextOffset = (current + 1 < state.LineOffsets.Count) ? state.LineOffsets[current + 1] : state.TotalBytes;
                long len = nextOffset - offset;

                if (len > 0)
                {
                    fs.Seek(offset, SeekOrigin.Begin);
                    int searchStartColumn = current == startLine
                        ? startColumn
                        : (backward ? int.MaxValue : 0);
                    int hitColumn = backward
                        ? FindLastInLine(fs, len, query, searchStartColumn, encoding)
                        : FindFirstInLine(fs, len, query, searchStartColumn, encoding);
                    if (hitColumn >= 0)
                    {
                        return (current, hitColumn, query.Length);
                    }
                }

                if (backward) current--;
                else current++;
            }

            return null;
        }, token);
    }

    private static int FindFirstInLine(
        Stream source,
        long byteLength,
        string query,
        int startColumn,
        Encoding encoding)
    {
        using var bounded = new BoundedReadStream(source, byteLength);
        using var reader = new StreamReader(
            bounded,
            encoding,
            detectEncodingFromByteOrderMarks: false,
            bufferSize: 64 * 1024,
            leaveOpen: true);
        char[] buffer = new char[8 * 1024];
        string tail = string.Empty;
        int totalCharsRead = 0;

        int charsRead;
        while ((charsRead = reader.Read(buffer, 0, buffer.Length)) > 0)
        {
            string chunk = tail + new string(buffer, 0, charsRead);
            int chunkStart = totalCharsRead - tail.Length;
            int localStart = Math.Max(0, startColumn - chunkStart);
            if (localStart <= chunk.Length)
            {
                int hit = chunk.IndexOf(query, localStart, StringComparison.OrdinalIgnoreCase);
                if (hit >= 0)
                {
                    int globalHit = chunkStart + hit;
                    if (globalHit >= startColumn)
                    {
                        return globalHit;
                    }
                }
            }

            tail = GetSearchTail(chunk, query.Length);
            totalCharsRead += charsRead;
        }

        return -1;
    }

    private static int FindLastInLine(
        Stream source,
        long byteLength,
        string query,
        int startColumn,
        Encoding encoding)
    {
        using var bounded = new BoundedReadStream(source, byteLength);
        using var reader = new StreamReader(
            bounded,
            encoding,
            detectEncodingFromByteOrderMarks: false,
            bufferSize: 64 * 1024,
            leaveOpen: true);
        char[] buffer = new char[8 * 1024];
        string tail = string.Empty;
        int totalCharsRead = 0;
        int lastHit = -1;

        int charsRead;
        while ((charsRead = reader.Read(buffer, 0, buffer.Length)) > 0)
        {
            string chunk = tail + new string(buffer, 0, charsRead);
            int chunkStart = totalCharsRead - tail.Length;
            int maxLocalHitStart = chunk.Length - query.Length;
            if (startColumn != int.MaxValue)
            {
                maxLocalHitStart = Math.Min(maxLocalHitStart, startColumn - chunkStart);
            }

            if (maxLocalHitStart >= 0)
            {
                int searchStartIndex = Math.Min(
                    chunk.Length - 1,
                    maxLocalHitStart + query.Length - 1);
                int hit = chunk.LastIndexOf(
                    query,
                    searchStartIndex,
                    searchStartIndex + 1,
                    StringComparison.OrdinalIgnoreCase);
                if (hit >= 0)
                {
                    int globalHit = chunkStart + hit;
                    if (globalHit <= startColumn || startColumn == int.MaxValue)
                    {
                        lastHit = globalHit;
                    }
                }
            }

            tail = GetSearchTail(chunk, query.Length);
            totalCharsRead += charsRead;
        }

        return lastHit;
    }

    private static string GetSearchTail(string text, int queryLength)
    {
        int tailLength = Math.Min(Math.Max(0, queryLength - 1), text.Length);
        return tailLength == 0 ? string.Empty : text[^tailLength..];
    }

    private sealed class BoundedReadStream : Stream
    {
        private readonly Stream _inner;
        private long _remaining;

        public BoundedReadStream(Stream inner, long length)
        {
            _inner = inner;
            _remaining = Math.Max(0, length);
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _remaining;
        public override long Position
        {
            get => 0;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_remaining <= 0 || count <= 0) return 0;
            int requested = (int)Math.Min(count, _remaining);
            int read = _inner.Read(buffer, offset, requested);
            _remaining -= read;
            return read;
        }

        public override int Read(Span<byte> buffer)
        {
            if (_remaining <= 0 || buffer.Length == 0) return 0;
            int requested = (int)Math.Min(buffer.Length, _remaining);
            int read = _inner.Read(buffer[..requested]);
            _remaining -= read;
            return read;
        }

        public override int ReadByte()
        {
            if (_remaining <= 0) return -1;
            int value = _inner.ReadByte();
            if (value >= 0) _remaining--;
            return value;
        }

        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static int AddSingleByteLineOffsets(
        List<long> offsets,
        byte[] buffer,
        int bytesRead,
        long currentOffset,
        ref bool pendingCr,
        int maxLinesToAdd = int.MaxValue)
    {
        int added = 0;
        for (int i = 0; i < bytesRead && added < maxLinesToAdd; i++)
        {
            byte current = buffer[i];
            if (pendingCr)
            {
                if (current == 0x0A)
                {
                    offsets.Add(currentOffset + i + 1);
                    added++;
                    pendingCr = false;
                    continue;
                }

                offsets.Add(currentOffset + i);
                added++;
                pendingCr = false;
            }

            if (current == 0x0D)
            {
                pendingCr = true;
            }
            else if (current == 0x0A)
            {
                offsets.Add(currentOffset + i + 1);
                added++;
            }
        }

        return added;
    }

    private static bool IsUtf16Encoding(Encoding? encoding)
    {
        return encoding != null && (encoding.CodePage == Encoding.Unicode.CodePage || encoding.CodePage == Encoding.BigEndianUnicode.CodePage);
    }

    private static long GetContentStartOffset(string filePath, Encoding? encoding)
    {
        if (!IsUtf16Encoding(encoding))
        {
            return 0;
        }

        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fs.Length < 2)
            {
                return 0;
            }

            int first = fs.ReadByte();
            int second = fs.ReadByte();
            if (encoding!.CodePage == Encoding.Unicode.CodePage && first == 0xFF && second == 0xFE)
            {
                return 2;
            }

            if (encoding.CodePage == Encoding.BigEndianUnicode.CodePage && first == 0xFE && second == 0xFF)
            {
                return 2;
            }
        }
        catch
        {
            return 0;
        }

        return 0;
    }

    private static int AddUtf16LineOffsets(
        IList<long> offsets,
        byte[] buffer,
        int bytesRead,
        long currentOffset,
        Encoding encoding,
        ref int carry,
        int maxToAdd = int.MaxValue)
    {
        int added = 0;
        int i = 0;

        if (carry >= 0 && bytesRead > 0)
        {
            if (IsUtf16Lf((byte)carry, buffer[0], encoding))
            {
                offsets.Add(currentOffset + 1);
                added++;
                if (added >= maxToAdd)
                {
                    carry = -1;
                    return added;
                }
            }

            carry = -1;
            i = 1;
        }

        for (; i + 1 < bytesRead; i += 2)
        {
            if (IsUtf16Lf(buffer[i], buffer[i + 1], encoding))
            {
                offsets.Add(currentOffset + i + 2);
                added++;
                if (added >= maxToAdd)
                {
                    return added;
                }
            }
        }

        if (i < bytesRead)
        {
            carry = buffer[i];
        }

        return added;
    }

    private static bool IsUtf16Lf(byte first, byte second, Encoding encoding)
    {
        if (encoding.CodePage == Encoding.Unicode.CodePage)
        {
            return first == 0x0A && second == 0x00;
        }

        return first == 0x00 && second == 0x0A;
    }
}
