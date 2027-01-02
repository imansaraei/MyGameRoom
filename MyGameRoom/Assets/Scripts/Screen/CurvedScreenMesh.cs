using System.Collections.Generic;
using UnityEngine;

namespace CineHDMI.Screen
{
    /// <summary>
    /// Generates procedural flat and concave cylindrical 16:9 meshes for the cinema screen
    /// and a slim 3D beveled OLED TV chassis bezel with chamfered normals for metallic sheen.
    /// Keeps flat screen geometry normalized [-0.5..0.5] so OVROverlay scales directly via lossyScale;
    /// bakes world-meter dimensions when curved.
    /// </summary>
    [RequireComponent(typeof(MeshFilter))]
    public sealed class CurvedScreenMesh : MonoBehaviour
    {
        public const float Aspect16x9 = 16f / 9f;
        public const float CornerRadiusRatio = 0.018f;  // Very slightly rounded corners (~1.8% of height)
        private const int CurveSegments = 48;
        private const int CornerArcSteps = 8;           // Smooth 8-step rounded corner arc
        public const float GlassThickness = 0.010f;     // F-013: Slimmer 1.0 cm architectural glass thickness
        public const float GlassBevel = 0.0015f;        // 1.5 mm polished 45-degree micro-bevel
        private const float GlassFrontZ = 0.0006f;      // 0.6 mm behind z=0 video quad (zero z-fighting)
        private const float WallMaskPadding = 0.10f;    // Slight margin around screen to prevent wall z-fighting
        private const float WallMaskOffsetZ = 0.014f;   // Behind back glass face (0.0106 m)

        [SerializeField] private MeshFilter screenMeshFilter;
        [SerializeField] private MeshFilter bezelMeshFilter;
        [SerializeField] private MeshFilter wallMaskMeshFilter;
        [SerializeField] private BoxCollider screenCollider;

        private Mesh _screenMesh;
        private Mesh _bezelMesh;
        private Mesh _wallMaskMesh;
        private float _lastWidth = -1f;
        private bool _lastCurved;
        private float _lastRadius = -1f;

        public float CurrentWidthMeters => _lastWidth > 0f ? _lastWidth : 2.2f;
        public float CurrentHeightMeters => CurrentWidthMeters / Aspect16x9;
        public bool IsCurved => _lastCurved;
        public MeshFilter WallMaskMeshFilter => wallMaskMeshFilter;

        private void Awake()
        {
            EnsureReferences();
        }

        private void OnDestroy()
        {
            if (_screenMesh != null) Destroy(_screenMesh);
            if (_bezelMesh != null) Destroy(_bezelMesh);
            if (_wallMaskMesh != null) Destroy(_wallMaskMesh);
        }

        private void EnsureReferences()
        {
            if (screenMeshFilter == null) screenMeshFilter = GetComponent<MeshFilter>();
            if (screenCollider == null) screenCollider = GetComponent<BoxCollider>();
        }

        public void ApplyGeometry(float widthMeters, bool curved, float curveRadiusMeters)
        {
            EnsureReferences();
            widthMeters = Mathf.Clamp(widthMeters, 0.8f, 5.0f);
            float heightMeters = widthMeters / Aspect16x9;
            float radius = Mathf.Max(curveRadiusMeters, widthMeters * 0.75f);

            bool needRebuild = _screenMesh == null ||
                               _lastCurved != curved ||
                               Mathf.Abs(_lastWidth - widthMeters) > 0.001f ||
                               (curved && Mathf.Abs(_lastRadius - radius) > 0.001f);

            if (needRebuild)
            {
                if (_screenMesh == null)
                {
                    _screenMesh = new Mesh { name = "ProceduralCinemaScreen" };
                    _screenMesh.MarkDynamic();
                }

                if (curved)
                {
                    BuildCurvedQuad(_screenMesh, widthMeters, heightMeters, radius, 0f);
                }
                else
                {
                    BuildFlatNormalizedQuad(_screenMesh);
                }

                if (screenMeshFilter != null)
                {
                    screenMeshFilter.sharedMesh = _screenMesh;
                }

                if (bezelMeshFilter != null)
                {
                    if (_bezelMesh == null)
                    {
                        _bezelMesh = new Mesh { name = "ProceduralGlassSlab" };
                        _bezelMesh.MarkDynamic();
                    }

                    if (curved)
                    {
                        BuildCurvedGlassSlab(_bezelMesh, widthMeters, heightMeters, radius);
                    }
                    else
                    {
                        BuildFlatGlassSlab(_bezelMesh, widthMeters, heightMeters);
                    }

                    bezelMeshFilter.sharedMesh = _bezelMesh;
                }

                if (wallMaskMeshFilter != null)
                {
                    if (_wallMaskMesh == null)
                    {
                        _wallMaskMesh = new Mesh { name = "ProceduralWallMask" };
                        _wallMaskMesh.MarkDynamic();
                    }

                    float maskW = widthMeters + WallMaskPadding;
                    float maskH = heightMeters + WallMaskPadding;
                    if (curved)
                    {
                        BuildCurvedQuad(_wallMaskMesh, maskW, maskH, radius, WallMaskOffsetZ);
                    }
                    else
                    {
                        BuildFlatSizedQuad(_wallMaskMesh, maskW, maskH, WallMaskOffsetZ);
                    }
                    wallMaskMeshFilter.sharedMesh = _wallMaskMesh;
                }
            }

            if (wallMaskMeshFilter != null)
            {
                wallMaskMeshFilter.transform.localPosition = Vector3.zero;
                wallMaskMeshFilter.transform.localRotation = Quaternion.identity;
                wallMaskMeshFilter.transform.localScale = Vector3.one;
            }

            // Always keep bezel transform in identity meters so bevel width stays physically accurate at all TV sizes.
            if (bezelMeshFilter != null)
            {
                bezelMeshFilter.transform.localPosition = Vector3.zero;
                bezelMeshFilter.transform.localRotation = Quaternion.identity;
                bezelMeshFilter.transform.localScale = Vector3.one;
            }

            // Flat mode keeps normalized vertices so OVROverlay reads exact width/height from lossyScale.
            if (curved)
            {
                transform.localScale = Vector3.one;
                if (screenCollider != null)
                {
                    float halfAngle = (widthMeters * 0.5f) / radius;
                    float chordWidth = 2f * radius * Mathf.Sin(halfAngle);
                    float sagitta = radius * (1f - Mathf.Cos(halfAngle));
                    screenCollider.center = new Vector3(0f, 0f, -sagitta * 0.5f);
                    screenCollider.size = new Vector3(chordWidth, heightMeters, Mathf.Max(0.04f, sagitta + 0.04f));
                }
            }
            else
            {
                transform.localScale = new Vector3(widthMeters, heightMeters, 1f);
                if (screenCollider != null)
                {
                    screenCollider.center = Vector3.zero;
                    screenCollider.size = new Vector3(1f, 1f, 0.04f);
                }
            }

            _lastWidth = widthMeters;
            _lastCurved = curved;
            _lastRadius = radius;
        }

        private static void BuildFlatNormalizedQuad(Mesh mesh)
        {
            BuildFlatSizedQuad(mesh, 1f, 1f, 0f);
        }

        private static void BuildFlatSizedQuad(Mesh mesh, float width, float height, float zOffset)
        {
            mesh.Clear();
            float hx = width * 0.5f;
            float hy = height * 0.5f;
            mesh.vertices = new[]
            {
                new Vector3(-hx, -hy, zOffset),
                new Vector3( hx, -hy, zOffset),
                new Vector3(-hx,  hy, zOffset),
                new Vector3( hx,  hy, zOffset)
            };
            mesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            mesh.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f)
            };
            mesh.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            mesh.RecalculateBounds();
        }

        private static void BuildCurvedQuad(Mesh mesh, float width, float height, float radius, float zOffset)
        {
            mesh.Clear();
            int cols = CurveSegments + 1;
            var verts = new Vector3[cols * 2];
            var norms = new Vector3[cols * 2];
            var uvs = new Vector2[cols * 2];
            var tris = new int[CurveSegments * 6];

            float halfH = height * 0.5f;
            float arcAngle = width / radius;

            for (int i = 0; i < cols; i++)
            {
                float u = (float)i / CurveSegments;
                float theta = (u - 0.5f) * arcAngle;
                float sinT = Mathf.Sin(theta);
                float cosT = Mathf.Cos(theta);

                float x = radius * sinT;
                float z = -radius * (1f - cosT) + zOffset;
                var n = new Vector3(-sinT, 0f, -cosT).normalized;

                int b = i * 2;
                verts[b] = new Vector3(x, -halfH, z);
                verts[b + 1] = new Vector3(x, halfH, z);
                norms[b] = n;
                norms[b + 1] = n;
                uvs[b] = new Vector2(u, 0f);
                uvs[b + 1] = new Vector2(u, 1f);
            }

            for (int i = 0; i < CurveSegments; i++)
            {
                int v = i * 2;
                int t = i * 6;
                tris[t + 0] = v + 0;
                tris[t + 1] = v + 1;
                tris[t + 2] = v + 2;
                tris[t + 3] = v + 1;
                tris[t + 4] = v + 3;
                tris[t + 5] = v + 2;
            }

            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
        }

        private static void BuildFlatGlassSlab(Mesh mesh, float width, float height)
        {
            float rOuter = Mathf.Clamp(height * CornerRadiusRatio, 0.006f, Mathf.Min(width, height) * 0.2f);
            BuildFlatGlassSlabMesh(mesh, width, height, rOuter, GlassFrontZ, GlassThickness, GlassBevel, includeFrontFace: false);
        }

        public static void BuildFlatGlassSlabMesh(
            Mesh mesh,
            float width,
            float height,
            float cornerRadius,
            float frontZ,
            float thickness,
            float bevel,
            bool includeFrontFace)
        {
            mesh.Clear();
            float rOuter = Mathf.Clamp(cornerRadius, 0.002f, Mathf.Min(width, height) * 0.45f);
            float safeBevel = Mathf.Clamp(bevel, 0.0005f, Mathf.Min(thickness * 0.45f, rOuter * 0.8f));
            float innerW = width - safeBevel * 2f;
            float innerH = height - safeBevel * 2f;
            float rInner = Mathf.Max(0.001f, rOuter - safeBevel);

            float zFront = frontZ;
            float zFrontMid = frontZ + safeBevel;
            float zBackMid = frontZ + thickness - safeBevel;
            float zBack = frontZ + thickness;

            int ringVerts = 4 * (CornerArcSteps + 1);
            int extraCapVerts = includeFrontFace ? (ringVerts + 1) : 0;
            var verts = new List<Vector3>(ringVerts * 6 + 1 + extraCapVerts);
            var norms = new List<Vector3>(ringVerts * 6 + 1 + extraCapVerts);
            var uvs = new List<Vector2>(ringVerts * 6 + 1 + extraCapVerts);
            var tris = new List<int>(ringVerts * 24 + (includeFrontFace ? ringVerts * 3 : 0));

            // Corners in CCW order when viewed from -Z: TR, TL, BL, BR
            int AddRoundedRectRing(float w, float h, float r, float z, float nOutWeight, float nZWeight)
            {
                int start = verts.Count;
                float hx = w * 0.5f - r;
                float hy = h * 0.5f - r;
                float invW = 1f / Mathf.Max(width, 0.001f);
                float invH = 1f / Mathf.Max(height, 0.001f);

                for (int c = 0; c < 4; c++)
                {
                    float cx = (c == 0 || c == 3) ? hx : -hx;
                    float cy = (c == 0 || c == 1) ? hy : -hy;
                    float startAngle = c * (Mathf.PI * 0.5f);

                    for (int s = 0; s <= CornerArcSteps; s++)
                    {
                        float a = startAngle + (s / (float)CornerArcSteps) * (Mathf.PI * 0.5f);
                        float cosA = Mathf.Cos(a);
                        float sinA = Mathf.Sin(a);
                        float x = cx + r * cosA;
                        float y = cy + r * sinA;

                        verts.Add(new Vector3(x, y, z));
                        Vector3 n = new Vector3(cosA * nOutWeight, sinA * nOutWeight, nZWeight).normalized;
                        norms.Add(n);
                        uvs.Add(new Vector2(x * invW + 0.5f, y * invH + 0.5f));
                    }
                }
                return start;
            }

            void ConnectRings(int aStart, int bStart)
            {
                for (int i = 0; i < ringVerts; i++)
                {
                    int next = (i + 1) % ringVerts;
                    tris.Add(aStart + i);
                    tris.Add(aStart + next);
                    tris.Add(bStart + next);

                    tris.Add(aStart + i);
                    tris.Add(bStart + next);
                    tris.Add(bStart + i);
                }
            }

            const float kDiag = 0.70710678f;
            // Optional front glass cap (-Z outward normal) for standalone UI panels
            if (includeFrontFace)
            {
                int frontCenterIdx = verts.Count;
                verts.Add(new Vector3(0f, 0f, zFront));
                norms.Add(Vector3.back);
                uvs.Add(new Vector2(0.5f, 0.5f));
                int frontRing = AddRoundedRectRing(innerW, innerH, rInner, zFront, 0f, -1f);
                for (int i = 0; i < ringVerts; i++)
                {
                    int next = (i + 1) % ringVerts;
                    tris.Add(frontCenterIdx);
                    tris.Add(frontRing + next);
                    tris.Add(frontRing + i);
                }
            }

            // Ring 0 -> Ring 1A: Front polished micro-bevel
            int r0 = AddRoundedRectRing(innerW, innerH, rInner, zFront, kDiag, -kDiag);
            int r1A = AddRoundedRectRing(width, height, rOuter, zFrontMid, kDiag, -kDiag);
            ConnectRings(r0, r1A);

            // Ring 1B -> Ring 2A: Pure outward-normal cut-glass perimeter wall
            int r1B = AddRoundedRectRing(width, height, rOuter, zFrontMid, 1f, 0f);
            int r2A = AddRoundedRectRing(width, height, rOuter, zBackMid, 1f, 0f);
            ConnectRings(r1B, r2A);

            // Ring 2B -> Ring 3: Back polished micro-bevel
            int r2B = AddRoundedRectRing(width, height, rOuter, zBackMid, kDiag, kDiag);
            int r3 = AddRoundedRectRing(innerW, innerH, rInner, zBack, kDiag, kDiag);
            ConnectRings(r2B, r3);

            // Back glass cap (+Z outward normal)
            int backCenterIdx = verts.Count;
            verts.Add(new Vector3(0f, 0f, zBack));
            norms.Add(Vector3.forward);
            uvs.Add(new Vector2(0.5f, 0.5f));
            int backRing = AddRoundedRectRing(innerW, innerH, rInner, zBack, 0f, 1f);
            for (int i = 0; i < ringVerts; i++)
            {
                int next = (i + 1) % ringVerts;
                tris.Add(backCenterIdx);
                tris.Add(backRing + i);
                tris.Add(backRing + next);
            }

            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
        }

        private static void BuildCurvedGlassSlab(Mesh mesh, float width, float height, float radius)
        {
            mesh.Clear();
            float halfH = height * 0.5f;
            float innerHalfH = halfH - GlassBevel;
            float arcAngle = width / radius;
            int cols = CurveSegments + 1;

            var verts = new List<Vector3>(cols * 14 + 8);
            var norms = new List<Vector3>(cols * 14 + 8);
            var uvs = new List<Vector2>(cols * 14 + 8);
            var tris = new List<int>(CurveSegments * 42 + 12);

            void AddStrip(float yBot, float yTop, float zBot, float zTop, float nY, float nZ, float vBot, float vTop, bool flipWinding)
            {
                int start = verts.Count;
                for (int i = 0; i < cols; i++)
                {
                    float u = (float)i / CurveSegments;
                    float theta = (u - 0.5f) * arcAngle;
                    float sinT = Mathf.Sin(theta);
                    float cosT = Mathf.Cos(theta);

                    float x = radius * sinT;
                    float zBase = -radius * (1f - cosT);
                    var nBase = new Vector3(-sinT, 0f, -cosT);
                    var n = (nBase * -nZ + Vector3.up * nY).normalized;

                    verts.Add(new Vector3(x, yBot, zBase + zBot));
                    verts.Add(new Vector3(x, yTop, zBase + zTop));
                    norms.Add(n);
                    norms.Add(n);
                    uvs.Add(new Vector2(u, vBot));
                    uvs.Add(new Vector2(u, vTop));
                }

                for (int i = 0; i < CurveSegments; i++)
                {
                    int v = start + i * 2;
                    if (!flipWinding)
                    {
                        tris.Add(v + 0); tris.Add(v + 1); tris.Add(v + 2);
                        tris.Add(v + 1); tris.Add(v + 3); tris.Add(v + 2);
                    }
                    else
                    {
                        tris.Add(v + 0); tris.Add(v + 2); tris.Add(v + 1);
                        tris.Add(v + 1); tris.Add(v + 2); tris.Add(v + 3);
                    }
                }
            }

            float zFront = GlassFrontZ;
            float zFrontMid = GlassFrontZ + GlassBevel;
            float zBackMid = GlassFrontZ + GlassThickness - GlassBevel;
            float zBack = GlassFrontZ + GlassThickness;

            // Top micro-bevel, 2.0 cm top edge, back micro-bevel
            AddStrip(innerHalfH, halfH, zFront, zFrontMid, 0.7071f, -0.7071f, 0.99f, 1.0f, false);
            AddStrip(halfH, halfH, zFrontMid, zBackMid, 1f, 0f, 0.97f, 0.99f, false);
            AddStrip(halfH, innerHalfH, zBackMid, zBack, 0.7071f, 0.7071f, 0.95f, 0.97f, false);

            // Bottom micro-bevel, 2.0 cm bottom edge, back micro-bevel
            AddStrip(-halfH, -innerHalfH, zFrontMid, zFront, -0.7071f, -0.7071f, 0.0f, 0.01f, false);
            AddStrip(-halfH, -halfH, zBackMid, zFrontMid, -1f, 0f, 0.01f, 0.03f, false);
            AddStrip(-innerHalfH, -halfH, zBack, zBackMid, -0.7071f, 0.7071f, 0.03f, 0.05f, false);

            // Solid back glass shell (+Z) — no front face to avoid z-fighting with video
            AddStrip(-innerHalfH, innerHalfH, zBack, zBack, 0f, 1f, 0.02f, 0.98f, true);

            // End caps (left & right 2.0 cm glass edges)
            void AddEndCap(float u, bool isRight)
            {
                float theta = (u - 0.5f) * arcAngle;
                float sinT = Mathf.Sin(theta);
                float cosT = Mathf.Cos(theta);
                float x = radius * sinT;
                float zBase = -radius * (1f - cosT);
                Vector3 tangent = new Vector3(cosT, 0f, -sinT).normalized;
                Vector3 n = isRight ? tangent : -tangent;

                int idx = verts.Count;
                verts.Add(new Vector3(x, -halfH, zBase + zFront));
                verts.Add(new Vector3(x,  halfH, zBase + zFront));
                verts.Add(new Vector3(x, -halfH, zBase + zBack));
                verts.Add(new Vector3(x,  halfH, zBase + zBack));
                norms.Add(n); norms.Add(n); norms.Add(n); norms.Add(n);
                uvs.Add(new Vector2(u, 0f)); uvs.Add(new Vector2(u, 1f));
                uvs.Add(new Vector2(u, 0f)); uvs.Add(new Vector2(u, 1f));
                if (isRight)
                {
                    tris.Add(idx + 0); tris.Add(idx + 1); tris.Add(idx + 2);
                    tris.Add(idx + 1); tris.Add(idx + 3); tris.Add(idx + 2);
                }
                else
                {
                    tris.Add(idx + 0); tris.Add(idx + 2); tris.Add(idx + 1);
                    tris.Add(idx + 1); tris.Add(idx + 2); tris.Add(idx + 3);
                }
            }

            AddEndCap(0f, false);
            AddEndCap(1f, true);

            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
        }

        /// <summary>
        /// F-014: Builds a sleek rounded-end Ambilight Light Stick mesh (default 60 cm long x 2.0 cm thick)
        /// oriented along local X so horizontal/vertical placement rotates cleanly by 90 degrees.
        /// </summary>
        public static Mesh BuildLightStickMesh(float lengthMeters = 0.60f, float thicknessMeters = 0.020f)
        {
            var mesh = new Mesh { name = "LightStickMesh" };
            float r = thicknessMeters * 0.5f;
            float halfBody = Mathf.Max(0.02f, (lengthMeters - thicknessMeters) * 0.5f);
            const int radialSegs = 14;
            const int capRings = 4;

            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var tris = new List<int>();

            void AddRing(float x, float ringRadius, float nxBias)
            {
                for (int i = 0; i <= radialSegs; i++)
                {
                    float a = (i / (float)radialSegs) * Mathf.PI * 2f;
                    float cy = Mathf.Cos(a);
                    float sz = Mathf.Sin(a);
                    verts.Add(new Vector3(x, cy * ringRadius, sz * ringRadius));
                    norms.Add(new Vector3(nxBias, cy, sz).normalized);
                }
            }

            int stride = radialSegs + 1;
            // Left cap rings (-X)
            for (int c = capRings; c >= 0; c--)
            {
                float t = (c / (float)capRings) * (Mathf.PI * 0.5f);
                float x = -halfBody - Mathf.Sin(t) * r;
                float rr = Mathf.Cos(t) * r;
                AddRing(x, Mathf.Max(0.0005f, rr), -Mathf.Sin(t));
            }
            // Right cap rings (+X)
            for (int c = 0; c <= capRings; c++)
            {
                float t = (c / (float)capRings) * (Mathf.PI * 0.5f);
                float x = halfBody + Mathf.Sin(t) * r;
                float rr = Mathf.Cos(t) * r;
                AddRing(x, Mathf.Max(0.0005f, rr), Mathf.Sin(t));
            }

            int totalRings = (capRings + 1) * 2;
            for (int ring = 0; ring < totalRings - 1; ring++)
            {
                int a = ring * stride;
                int b = (ring + 1) * stride;
                for (int i = 0; i < radialSegs; i++)
                {
                    tris.Add(a + i);
                    tris.Add(b + i);
                    tris.Add(b + i + 1);
                    tris.Add(a + i);
                    tris.Add(b + i + 1);
                    tris.Add(a + i + 1);
                }
            }

            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
