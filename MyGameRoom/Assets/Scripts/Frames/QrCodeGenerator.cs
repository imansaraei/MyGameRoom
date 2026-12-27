using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace CineHDMI.Frames
{
    /// <summary>
    /// Minimal pure-C# ISO/IEC 18004 Byte-mode QR Code encoder (Versions 2 &amp; 3, ECC Level L, Mask 0).
    /// Supports URLs up to 53 UTF-8 bytes with zero external dependencies.
    /// </summary>
    public static class QrCodeGenerator
    {
        private static readonly int[] GfExp = new int[512];
        private static readonly int[] GfLog = new int[256];
        private static bool _tablesReady;

        private static void EnsureGfTables()
        {
            if (_tablesReady) return;
            int x = 1;
            for (int i = 0; i < 255; i++)
            {
                GfExp[i] = x;
                GfLog[x] = i;
                x <<= 1;
                if ((x & 0x100) != 0) x ^= 0x11D;
            }
            for (int i = 255; i < 512; i++) GfExp[i] = GfExp[i - 255];
            _tablesReady = true;
        }

        private static int GfMul(int a, int b)
        {
            if (a == 0 || b == 0) return 0;
            return GfExp[GfLog[a] + GfLog[b]];
        }

        private static byte[] BuildRsGenerator(int eccCount)
        {
            byte[] poly = { 1 };
            for (int i = 0; i < eccCount; i++)
            {
                byte[] next = new byte[poly.Length + 1];
                int factor = GfExp[i];
                for (int j = 0; j < poly.Length; j++)
                {
                    next[j] ^= poly[j];
                    next[j + 1] ^= (byte)GfMul(poly[j], factor);
                }
                poly = next;
            }
            return poly;
        }

        private static byte[] ComputeRsEcc(byte[] data, int eccCount)
        {
            byte[] gen = BuildRsGenerator(eccCount);
            byte[] buf = new byte[data.Length + eccCount];
            Array.Copy(data, buf, data.Length);
            for (int i = 0; i < data.Length; i++)
            {
                byte coef = buf[i];
                if (coef == 0) continue;
                for (int j = 0; j < gen.Length; j++)
                {
                    buf[i + j] ^= (byte)GfMul(gen[j], coef);
                }
            }
            byte[] ecc = new byte[eccCount];
            Array.Copy(buf, data.Length, ecc, 0, eccCount);
            return ecc;
        }

        private static void AppendBits(List<bool> bits, int value, int bitCount)
        {
            for (int i = bitCount - 1; i >= 0; i--)
            {
                bits.Add(((value >> i) & 1) != 0);
            }
        }

        public static bool[,] EncodeMatrix(string text)
        {
            EnsureGfTables();
            byte[] bytes = Encoding.UTF8.GetBytes(text ?? string.Empty);

            int version;
            int dataCap;
            int eccCount;
            int alignPos;
            if (bytes.Length <= 32)
            {
                version = 2;
                dataCap = 34;
                eccCount = 10;
                alignPos = 18;
            }
            else if (bytes.Length <= 53)
            {
                version = 3;
                dataCap = 55;
                eccCount = 15;
                alignPos = 22;
            }
            else
            {
                // Truncate safely if an unusually long URL is ever passed
                version = 3;
                dataCap = 55;
                eccCount = 15;
                alignPos = 22;
                Array.Resize(ref bytes, 53);
            }

            // 1. Build data codeword stream (Byte mode 0100 + 8-bit count + payload + terminator + padding)
            var bits = new List<bool>(dataCap * 8);
            AppendBits(bits, 0b0100, 4);
            AppendBits(bits, bytes.Length, 8);
            for (int i = 0; i < bytes.Length; i++) AppendBits(bits, bytes[i], 8);

            int maxBits = dataCap * 8;
            int term = Math.Min(4, maxBits - bits.Count);
            for (int i = 0; i < term; i++) bits.Add(false);
            while (bits.Count % 8 != 0) bits.Add(false);

            byte[] dataCw = new byte[dataCap];
            int idx = 0;
            for (int i = 0; i < bits.Count; i += 8)
            {
                byte b = 0;
                for (int k = 0; k < 8; k++)
                {
                    if (bits[i + k]) b |= (byte)(1 << (7 - k));
                }
                dataCw[idx++] = b;
            }

            byte[] padBytes = { 0xEC, 0x11 };
            int p = 0;
            while (idx < dataCap)
            {
                dataCw[idx++] = padBytes[p++ & 1];
            }

            // 2. Append Reed-Solomon ECC codewords
            byte[] eccCw = ComputeRsEcc(dataCw, eccCount);
            var stream = new List<bool>((dataCap + eccCount) * 8);
            for (int i = 0; i < dataCw.Length; i++) AppendBits(stream, dataCw[i], 8);
            for (int i = 0; i < eccCw.Length; i++) AppendBits(stream, eccCw[i], 8);

            // 3. Allocate matrix & place function patterns
            int size = 17 + version * 4;
            bool[,] modules = new bool[size, size];
            bool[,] isFunc = new bool[size, size];

            void SetFunc(int r, int c, bool dark)
            {
                if (r < 0 || c < 0 || r >= size || c >= size) return;
                modules[r, c] = dark;
                isFunc[r, c] = true;
            }

            void DrawFinder(int r0, int c0)
            {
                for (int dr = -1; dr <= 7; dr++)
                {
                    for (int dc = -1; dc <= 7; dc++)
                    {
                        int r = r0 + dr, c = c0 + dc;
                        if (r < 0 || c < 0 || r >= size || c >= size) continue;
                        bool inOuter = dr >= 0 && dr <= 6 && dc >= 0 && dc <= 6;
                        bool dark = inOuter && (dr == 0 || dr == 6 || dc == 0 || dc == 6 || (dr >= 2 && dr <= 4 && dc >= 2 && dc <= 4));
                        SetFunc(r, c, dark);
                    }
                }
            }

            DrawFinder(0, 0);
            DrawFinder(0, size - 7);
            DrawFinder(size - 7, 0);

            // Timing patterns
            for (int i = 8; i < size - 8; i++)
            {
                SetFunc(6, i, (i & 1) == 0);
                SetFunc(i, 6, (i & 1) == 0);
            }

            // Alignment pattern (V2: (18,18), V3: (22,22))
            for (int dr = -2; dr <= 2; dr++)
            {
                for (int dc = -2; dc <= 2; dc++)
                {
                    bool dark = Math.Abs(dr) == 2 || Math.Abs(dc) == 2 || (dr == 0 && dc == 0);
                    SetFunc(alignPos + dr, alignPos + dc, dark);
                }
            }

            // Dark module
            SetFunc(4 * version + 9, 8, true);

            // Reserve format info strips
            for (int i = 0; i <= 8; i++)
            {
                if (!isFunc[8, i]) SetFunc(8, i, false);
                if (!isFunc[i, 8]) SetFunc(i, 8, false);
            }
            for (int i = size - 8; i < size; i++)
            {
                SetFunc(8, i, false);
                SetFunc(i, 8, false);
            }

            // 4. Zig-zag place data + ECC bits, applying Mask 0: (r + c) % 2 == 0
            int bitPos = 0;
            bool goingUp = true;
            for (int col = size - 1; col >= 1; col -= 2)
            {
                if (col == 6) col--;
                for (int step = 0; step < size; step++)
                {
                    int r = goingUp ? (size - 1 - step) : step;
                    for (int dc = 0; dc < 2; dc++)
                    {
                        int c = col - dc;
                        if (isFunc[r, c]) continue;
                        bool dark = bitPos < stream.Count && stream[bitPos];
                        bitPos++;
                        if (((r + c) & 1) == 0) dark = !dark; // Mask 0
                        modules[r, c] = dark;
                    }
                }
                goingUp = !goingUp;
            }

            // 5. Write format info for ECC-L (01) + Mask 0 (000) -> BCH(15,5) XOR 0x5412 = 0x77C4
            const int formatBits = 0x77C4;
            for (int i = 0; i <= 5; i++) modules[8, i] = ((formatBits >> i) & 1) != 0;
            modules[8, 7] = ((formatBits >> 6) & 1) != 0;
            modules[8, 8] = ((formatBits >> 7) & 1) != 0;
            modules[7, 8] = ((formatBits >> 8) & 1) != 0;
            for (int i = 9; i < 15; i++) modules[14 - i, 8] = ((formatBits >> i) & 1) != 0;

            for (int i = 0; i < 8; i++) modules[size - 1 - i, 8] = ((formatBits >> i) & 1) != 0;
            for (int i = 8; i < 15; i++) modules[8, size - 15 + i] = ((formatBits >> i) & 1) != 0;

            return modules;
        }

        public static Texture2D GenerateTexture(string text, int pixelsPerModule = 10)
        {
            bool[,] mat = EncodeMatrix(text);
            int n = mat.GetLength(0);
            const int quiet = 4;
            int totalMods = n + quiet * 2;
            int texSize = totalMods * pixelsPerModule;

            var tex = new Texture2D(texSize, texSize, TextureFormat.RGBA32, false)
            {
                name = "QrCodeTexture",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };

            var px = new Color32[texSize * texSize];
            var white = new Color32(255, 255, 255, 255);
            var black = new Color32(15, 18, 24, 255);

            for (int y = 0; y < texSize; y++)
            {
                int modY = totalMods - 1 - (y / pixelsPerModule) - quiet;
                int rowOff = y * texSize;
                for (int x = 0; x < texSize; x++)
                {
                    int modX = (x / pixelsPerModule) - quiet;
                    bool dark = modY >= 0 && modY < n && modX >= 0 && modX < n && mat[modY, modX];
                    px[rowOff + x] = dark ? black : white;
                }
            }

            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }
    }
}
