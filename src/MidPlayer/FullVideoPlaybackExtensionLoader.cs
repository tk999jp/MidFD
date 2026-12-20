namespace MidFD;

internal static class FullVideoPlaybackExtensionLoader
{
    // Full and Standalone remain separate build/package configurations. The
    // rejected LibVLC extension is not dynamically loaded or exposed at runtime.
    internal static bool IsAvailable => false;
}
