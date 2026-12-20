using System;

namespace MidFD.Runtime;

internal enum BrowserIncrementalSearchMode
{
    None,
    AtSign,
    ShiftHold
}

internal readonly record struct BrowserIncrementalSearchQuery(
    string Buffer,
    string SearchPrefix,
    bool IsCycle,
    bool IsEmpty);

internal sealed class BrowserIncrementalSearchSession
{
    public const long AtSignTimeoutMilliseconds = 3000;
    public const long ShiftTimeoutMilliseconds = 1000;

    public BrowserIncrementalSearchMode Mode { get; private set; }
    public string Buffer { get; private set; } = string.Empty;
    public long LastInputTick { get; private set; }
    public bool IsActive => Mode != BrowserIncrementalSearchMode.None;

    public void BeginAtSign(long nowTick)
    {
        Mode = BrowserIncrementalSearchMode.AtSign;
        Buffer = string.Empty;
        LastInputTick = nowTick;
    }

    public bool IsAtSignExpired(long nowTick)
    {
        return Mode == BrowserIncrementalSearchMode.AtSign &&
               Buffer.Length > 0 &&
               unchecked(nowTick - LastInputTick) >= AtSignTimeoutMilliseconds;
    }

    public bool TryAppendAtSign(char value, long nowTick, out BrowserIncrementalSearchQuery query)
    {
        if (Mode != BrowserIncrementalSearchMode.AtSign || IsAtSignExpired(nowTick))
        {
            if (Mode == BrowserIncrementalSearchMode.AtSign)
            {
                Reset();
            }
            query = default;
            return false;
        }

        if (char.IsControl(value))
        {
            query = default;
            return false;
        }

        Buffer += value;
        LastInputTick = nowTick;
        query = BuildQuery();
        return true;
    }

    public bool TryBackspaceAtSign(long nowTick, out BrowserIncrementalSearchQuery query)
    {
        if (Mode != BrowserIncrementalSearchMode.AtSign || IsAtSignExpired(nowTick))
        {
            if (Mode == BrowserIncrementalSearchMode.AtSign)
            {
                Reset();
            }
            query = default;
            return false;
        }

        LastInputTick = nowTick;
        if (Buffer.Length > 0)
        {
            Buffer = Buffer[..^1];
        }
        query = BuildQuery();
        return true;
    }

    public BrowserIncrementalSearchQuery AppendShiftLetter(char letter, long nowTick)
    {
        char upper = char.ToUpperInvariant(letter);
        if (Mode != BrowserIncrementalSearchMode.ShiftHold ||
            unchecked(nowTick - LastInputTick) >= ShiftTimeoutMilliseconds)
        {
            Mode = BrowserIncrementalSearchMode.ShiftHold;
            Buffer = string.Empty;
        }

        Buffer += upper;
        LastInputTick = nowTick;
        return BuildQuery();
    }

    public bool Reset()
    {
        if (Mode == BrowserIncrementalSearchMode.None && Buffer.Length == 0 && LastInputTick == 0)
        {
            return false;
        }

        Mode = BrowserIncrementalSearchMode.None;
        Buffer = string.Empty;
        LastInputTick = 0;
        return true;
    }

    public BrowserIncrementalSearchQuery BuildQuery()
    {
        if (Buffer.Length == 0)
        {
            return new BrowserIncrementalSearchQuery(string.Empty, string.Empty, IsCycle: false, IsEmpty: true);
        }

        bool isCycle = false;
        if (Buffer.Length > 1)
        {
            char first = char.ToUpperInvariant(Buffer[0]);
            isCycle = true;
            for (int i = 1; i < Buffer.Length; i++)
            {
                if (char.ToUpperInvariant(Buffer[i]) != first)
                {
                    isCycle = false;
                    break;
                }
            }
        }

        string searchPrefix = isCycle ? Buffer[..1] : Buffer;
        return new BrowserIncrementalSearchQuery(Buffer, searchPrefix, isCycle, IsEmpty: false);
    }
}
