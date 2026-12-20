using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MidFD.Services;

public static class ClipboardImagePasteService
{
    public static string SavePngToDirectory(Image image, string directoryPath, DateTime? now = null)
        => SavePngToDirectoryVerified(image, directoryPath, now).Path;

    internal static CreatedFileResult SavePngToDirectoryVerified(Image image, string directoryPath, DateTime? now = null)
    {
        Directory.CreateDirectory(directoryPath);

        string fileName = BuildDefaultFileName(now ?? DateTime.Now);
        string fullPath = Path.Combine(directoryPath, fileName);
        using var bitmap = new Bitmap(image);

        for (int attempt = 0; attempt < 32; attempt++)
        {
            string candidate = attempt == 0 && !File.Exists(fullPath) && !Directory.Exists(fullPath)
                ? fullPath
                : FileOperationService.GetUniquePathStartingAtOne(fullPath);

            SafeFileHandle handle = CreateFileW(
                VerifiedFileSystemOperations.ToExtendedWindowsPath(candidate),
                VerifiedFileSystemOperations.GenericWrite | VerifiedFileSystemOperations.DeleteAccess,
                0u,
                IntPtr.Zero,
                1u, // CREATE_NEW
                0x00000080u, // FILE_ATTRIBUTE_NORMAL
                IntPtr.Zero);

            if (handle.IsInvalid)
            {
                int win32Error = Marshal.GetLastWin32Error();
                handle.Dispose();
                if (win32Error is 80 or 183) // ERROR_FILE_EXISTS / ERROR_ALREADY_EXISTS
                {
                    continue;
                }

                throw new IOException(
                    $"クリップボード画像ファイルを作成できませんでした (Win32 {win32Error}): {candidate}",
                    unchecked((int)0x80070000 | (win32Error & 0xFFFF)));
            }

            FileStream stream;
            try
            {
                stream = new FileStream(handle, FileAccess.Write, bufferSize: 4096, isAsync: false);
            }
            catch
            {
                TryMarkDeleteOnClose(handle, candidate);
                handle.Dispose();
                throw;
            }

            try
            {
                bitmap.Save(stream, ImageFormat.Png);
                stream.Flush(flushToDisk: false);
                VerifiedObjectStamp identity = VerifiedFileSystemOperations.CaptureFromHandle(handle, candidate);
                stream.Dispose();
                return new CreatedFileResult(candidate, identity);
            }
            catch
            {
                TryMarkDeleteOnClose(handle, candidate);
                stream.Dispose();
                throw;
            }
        }

        throw new IOException($"クリップボード画像ファイル用の競合しない名前を生成できませんでした: {fullPath}");
    }

    private static void TryMarkDeleteOnClose(SafeFileHandle handle, string path)
    {
        try
        {
            VerifiedFileSystemOperations.MarkHandleForDeletion(handle, path);
        }
        catch
        {
            // Keep failure reporting focused on the original write error.
        }
    }

    public static string BuildDefaultFileName(DateTime now)
    {
        return $"Clipboard_{now:yyyyMMdd_HHmmss}.png";
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFileW(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        IntPtr securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);
}
