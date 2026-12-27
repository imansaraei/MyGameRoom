using UnityEngine;

namespace CineHDMI.Video
{
    public interface IVideoSource
    {
        Texture CurrentTexture { get; }
        bool IsLiveSignal { get; }
        bool FlipY { get; }
        int Width { get; }
        int Height { get; }
        string SourceLabel { get; }
        void Tick();
    }
}
