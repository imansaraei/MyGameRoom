using UnityEngine;

namespace CineHDMI.Video
{
    /// <summary>
    /// Animated test-pattern video source rendered into a 16:9 RenderTexture.
    /// Used automatically when no live HDMI capture card is streaming.
    /// </summary>
    public sealed class MockVideoSource : MonoBehaviour, IVideoSource
    {
        [SerializeField] private int width = 1280;
        [SerializeField] private int height = 720;
        [SerializeField] private Shader testPatternShader;

        private RenderTexture _renderTexture;
        private Material _material;

        public Texture CurrentTexture => _renderTexture;
        public bool IsLiveSignal => false;
        public bool FlipY => false;
        public int Width => width;
        public int Height => height;
        public string SourceLabel => $"Test Pattern ({width}x{height})";

        private void Awake()
        {
            if (testPatternShader == null)
            {
                testPatternShader = Shader.Find("CineHDMI/TestPatternVideo");
            }
            if (testPatternShader != null)
            {
                _material = new Material(testPatternShader);
            }
            _renderTexture = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32)
            {
                name = "MockTestPatternRT",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            _renderTexture.Create();
        }

        public void Tick()
        {
            if (_renderTexture == null || _material == null)
            {
                return;
            }
            Graphics.Blit(null, _renderTexture, _material);
        }

        private void OnDestroy()
        {
            if (_renderTexture != null)
            {
                _renderTexture.Release();
                Destroy(_renderTexture);
            }
            if (_material != null)
            {
                Destroy(_material);
            }
        }
    }
}
