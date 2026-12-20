using MidFD.Configuration;

namespace MidFD;

internal static class VideoPlaybackBackendFactory
{
    internal static IVideoPlaybackBackend Create(string? selectedBackend)
        => new MediaFoundationPlaybackBackend();
}
