namespace MidFD.Helpers;

internal static class LogdiskDropdownLayoutPolicy
{
    public static bool IsNativeHistoryShortcut(Keys keyData)
    {
        Keys keyCode = keyData & Keys.KeyCode;
        return keyCode == Keys.Down && (keyData & (Keys.Control | Keys.Alt)) != Keys.None;
    }
}
