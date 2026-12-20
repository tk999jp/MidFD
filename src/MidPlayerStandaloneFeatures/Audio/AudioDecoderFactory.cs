using NAudio.Wave;
using MidFD.Standalone;
using MidFD.Localization;

namespace MidFD.StandaloneAudio;

internal static class AudioDecoderFactory
{
    public static AudioFileReader Open(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string extension = Path.GetExtension(path);
        if (!StandaloneMediaCatalog.IsAudioExtension(extension))
            throw new InvalidDataException(AppLocalization.Current.Format("player.error.audioFileFormatUnsupported", extension));

        try
        {
            // AudioFileReader uses PCM/float conversion and Windows Media Foundation
            // readers for compressed formats supported by the installed OS.
            return new AudioFileReader(Path.GetFullPath(path));
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or FormatException
                                  or UnauthorizedAccessException or NotSupportedException)
        {
            throw new InvalidDataException(
                AppLocalization.Current.Format("player.error.audioDecodeFailed", ex.Message), ex);
        }
    }
}
