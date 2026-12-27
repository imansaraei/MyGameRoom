using UnityEngine;

namespace CineHDMI.UI
{
    /// <summary>
    /// Generates crisp, anti-aliased SDF Fluid Glass 9-slice sprites once at runtime:
    /// clear glassy upper/center region, richer liquid pool toward the bottom,
    /// bright white top specular rim, soft bottom bounce, and delicate refractive contour.
    /// </summary>
    public static class UiSkinGenerator
    {
        private static Sprite _cardSprite;
        private static Sprite _pillButtonSprite;
        private static Sprite _capsuleSprite;
        private static Sprite _circleKnobSprite;
        private static Sprite _ringCursorSprite;

        public static Sprite CardSprite => _cardSprite ??= BuildFluidGlassSprite(160, 160, 30f, 36, isCapsule: false);
        public static Sprite PillButtonSprite => _pillButtonSprite ??= BuildFluidGlassSprite(192, 96, 46f, 47, isCapsule: true);
        public static Sprite CapsuleSprite => _capsuleSprite ??= BuildFluidGlassSprite(192, 96, 46f, 47, isCapsule: true);
        public static Sprite CircleKnobSprite => _circleKnobSprite ??= BuildCircleSprite(64, 0.34f, 0.48f, false);
        public static Sprite RingCursorSprite => _ringCursorSprite ??= BuildCircleSprite(64, 0.34f, 0.48f, true);

        private static Sprite BuildFluidGlassSprite(
            int width,
            int height,
            float cornerRadius,
            int sliceBorder,
            bool isCapsule)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = isCapsule ? $"FluidCapsule_{width}x{height}" : $"FluidCard_{width}x{height}",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            var pixels = new Color32[width * height];
            float hx = width * 0.5f - 1.5f;
            float hy = height * 0.5f - 1.5f;
            float rClamp = Mathf.Min(cornerRadius, Mathf.Min(hx, hy));

            for (int y = 0; y < height; y++)
            {
                float ny = (float)y / (height - 1); // 0 bottom, 1 top
                float py = (y + 0.5f) - height * 0.5f;
                for (int x = 0; x < width; x++)
                {
                    float px = (x + 0.5f) - width * 0.5f;
                    float dist = RoundedRectSdf(px, py, hx, hy, rClamp);

                    float bodyAlpha = Mathf.Clamp01(0.5f - dist);
                    if (bodyAlpha <= 0.001f)
                    {
                        pixels[y * width + x] = new Color32(255, 255, 255, 0);
                        continue;
                    }

                    // Fluid Glass alpha profile: clear upper/center, richer liquid color pooling near bottom
                    float lowerPool = Mathf.SmoothStep(0.68f, 0.0f, ny);
                    float alphaCurve = Mathf.Lerp(isCapsule ? 0.34f : 0.28f, isCapsule ? 0.84f : 0.56f, lowerPool);

                    // Soft vertical liquid thickness shading (neutral white base so Image.color tints cleanly)
                    float baseR = 0.96f, baseG = 0.97f, baseB = 1.0f;
                    float innerDist = Mathf.Max(0f, -dist);

                    // Brilliant crisp white specular rim along the top inner curve
                    float topSpecBand = Mathf.Clamp01(1f - Mathf.Abs(innerDist - 2.0f) / 2.6f) * Mathf.SmoothStep(0.35f, 0.98f, ny);
                    // Softer white caustic bounce along the bottom inner edge
                    float botBounceBand = Mathf.Clamp01(1f - Mathf.Abs(innerDist - 1.8f) / 2.2f) * Mathf.SmoothStep(0.38f, 0.02f, ny) * 0.65f;
                    // Side meniscus faint highlight
                    float sideRim = Mathf.Clamp01(1f - Mathf.Abs(innerDist - 1.5f) / 2.0f) * 0.22f;

                    float whiteGlow = Mathf.Clamp01(topSpecBand * 0.95f + botBounceBand + sideRim);

                    // Delicate darker refractive contour right along the outer boundary (1.5 px)
                    float outerContour = Mathf.Clamp01(1f - innerDist / 1.8f);
                    float contourDark = outerContour * (isCapsule ? 0.28f : 0.32f);

                    float lumR = Mathf.Clamp01(baseR * (1f - contourDark) + (1f - baseR) * whiteGlow);
                    float lumG = Mathf.Clamp01(baseG * (1f - contourDark) + (1f - baseG) * whiteGlow);
                    float lumB = Mathf.Clamp01(baseB * (1f - contourDark) + (1f - baseB) * whiteGlow);

                    float outA = bodyAlpha * Mathf.Clamp01(Mathf.Max(alphaCurve, whiteGlow * 0.96f) + outerContour * 0.42f);

                    pixels[y * width + x] = new Color32(
                        (byte)Mathf.RoundToInt(lumR * 255f),
                        (byte)Mathf.RoundToInt(lumG * 255f),
                        (byte)Mathf.RoundToInt(lumB * 255f),
                        (byte)Mathf.RoundToInt(outA * 255f));
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, true);

            var border = new Vector4(sliceBorder, sliceBorder, sliceBorder, sliceBorder);
            return Sprite.Create(tex, new Rect(0f, 0f, width, height), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
        }

        private static Sprite BuildCircleSprite(int size, float innerRadiusNorm, float outerGlowNorm, bool hollowRing)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = hollowRing ? "UiRingCursor" : "UiCircleKnob",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float py = (y + 0.5f) / size - 0.5f;
                for (int x = 0; x < size; x++)
                {
                    float px = (x + 0.5f) / size - 0.5f;
                    float r = Mathf.Sqrt(px * px + py * py);
                    float alpha;

                    if (hollowRing)
                    {
                        float ring = Mathf.Clamp01(1f - Mathf.Abs(r - innerRadiusNorm) / 0.055f);
                        float dot = Mathf.Clamp01(1f - (r - 0.09f) / 0.04f);
                        float halo = Mathf.Clamp01(1f - r / outerGlowNorm) * 0.25f;
                        alpha = Mathf.Clamp01(Mathf.Max(ring, dot * 0.85f) + halo);
                    }
                    else
                    {
                        float core = Mathf.Clamp01(0.5f - (r - innerRadiusNorm) * size);
                        float glow = Mathf.Clamp01(1f - (r - innerRadiusNorm) / (outerGlowNorm - innerRadiusNorm));
                        glow *= glow * 0.42f;
                        alpha = Mathf.Clamp01(core + (1f - core) * glow);
                    }

                    byte a = (byte)Mathf.RoundToInt(alpha * 255f);
                    pixels[y * size + x] = new Color32(255, 255, 255, a);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        private static float RoundedRectSdf(float px, float py, float hx, float hy, float r)
        {
            float qx = Mathf.Abs(px) - hx + r;
            float qy = Mathf.Abs(py) - hy + r;
            float ox = Mathf.Max(qx, 0f);
            float oy = Mathf.Max(qy, 0f);
            return Mathf.Sqrt(ox * ox + oy * oy) + Mathf.Min(Mathf.Max(qx, qy), 0f) - r;
        }
    }
}
