using System;
using System.Collections.Generic;
using Meta.XR.MRUtilityKit;
using UnityEngine;

namespace CineHDMI.Core
{
    /// <summary>
    /// F-012: Binds wall-mounted frames, screen, lights, and widgets to MRUK wall anchor UUIDs
    /// + local wall XY coordinates + standoff so they automatically recalibrate on Quest reboot
    /// or relaunch when the Horizon OS room coordinate frame shifts slightly.
    /// </summary>
    public sealed class RoomAnchorRecalibrator : MonoBehaviour
    {
        private const float NearestWallFallbackMeters = 1.2f;

        public event Action OnRoomRecalibrated;

        public bool IsRoomLoaded { get; private set; }
        public int WallCount { get; private set; }
        public string StatusMessage { get; private set; } = "Waiting for room scan...";

        private void Start()
        {
            TryRegisterMrukCallback();
        }

        private void TryRegisterMrukCallback()
        {
            if (MRUK.Instance == null)
            {
                StatusMessage = "No MRUK scene (world poses active)";
                return;
            }
            MRUK.Instance.RegisterSceneLoadedCallback(OnMrukSceneLoaded);
            if (MRUK.Instance.GetCurrentRoom() != null)
            {
                OnMrukSceneLoaded();
            }
        }

        private void OnMrukSceneLoaded()
        {
            IsRoomLoaded = true;
            var room = MRUK.Instance != null ? MRUK.Instance.GetCurrentRoom() : null;
            WallCount = room != null && room.WallAnchors != null ? room.WallAnchors.Count : 0;
            StatusMessage = $"Room loaded ({WallCount} walls) — recalibrated";
            Debug.Log($"[RoomAnchorRecalibrator] {StatusMessage}");
            OnRoomRecalibrated?.Invoke();
        }

        public void RecalibrateRoomNow()
        {
            if (MRUK.Instance == null)
            {
                StatusMessage = "MRUK unavailable — kept current poses";
                return;
            }
            var room = MRUK.Instance.GetCurrentRoom();
            if (room != null)
            {
                IsRoomLoaded = true;
                WallCount = room.WallAnchors != null ? room.WallAnchors.Count : 0;
                StatusMessage = $"Recalibrated against {WallCount} walls";
                OnRoomRecalibrated?.Invoke();
            }
            else
            {
                StatusMessage = "Reloading room anchors...";
                MRUK.Instance.LoadSceneFromDevice();
            }
        }

        /// <summary>
        /// Computes the closest MRUK wall anchor for a world position and records its UUID
        /// and local XY coordinates in the anchor's frame.
        /// </summary>
        public bool BindToWall(
            Vector3 worldPos,
            Vector3 worldNormal,
            out string anchorUuid,
            out float localX,
            out float localY)
        {
            anchorUuid = string.Empty;
            localX = 0f;
            localY = 0f;

            var room = MRUK.Instance != null ? MRUK.Instance.GetCurrentRoom() : null;
            if (room == null || room.WallAnchors == null || room.WallAnchors.Count == 0)
            {
                return false;
            }

            MRUKAnchor best = FindBestWall(room.WallAnchors, worldPos, worldNormal, 2.5f);
            if (best == null) return false;

            anchorUuid = best.Anchor.Uuid.ToString();
            Vector3 local = best.transform.InverseTransformPoint(worldPos);
            localX = local.x;
            localY = local.y;
            return true;
        }

        /// <summary>
        /// Resolves a previously bound wall-space pose back to world space using exact UUID match
        /// first, then nearest parallel wall within 1.2 m as a graceful fallback.
        /// </summary>
        public bool ResolveWallPose(
            string anchorUuid,
            float localX,
            float localY,
            float standOffMeters,
            Vector3 fallbackWorldPos,
            Vector3 fallbackWorldNormal,
            out Vector3 resolvedPos,
            out Vector3 resolvedNormal)
        {
            resolvedPos = fallbackWorldPos;
            resolvedNormal = fallbackWorldNormal.sqrMagnitude > 0.0001f ? fallbackWorldNormal.normalized : Vector3.back;

            var room = MRUK.Instance != null ? MRUK.Instance.GetCurrentRoom() : null;
            if (room == null || room.WallAnchors == null || room.WallAnchors.Count == 0)
            {
                return false;
            }

            MRUKAnchor matched = null;
            if (!string.IsNullOrEmpty(anchorUuid))
            {
                for (int i = 0; i < room.WallAnchors.Count; i++)
                {
                    var wall = room.WallAnchors[i];
                    if (wall != null && string.Equals(wall.Anchor.Uuid.ToString(), anchorUuid, StringComparison.OrdinalIgnoreCase))
                    {
                        matched = wall;
                        break;
                    }
                }
            }

            if (matched != null)
            {
                Vector3 wallNormal = GetInwardWallNormal(matched, fallbackWorldPos);
                // Reconstruct world position using local XY on the wall plane + current standoff
                Vector3 localPt = new Vector3(localX, localY, 0f);
                Vector3 onPlane = matched.transform.TransformPoint(localPt);
                // Project cleanly onto wall's current plane and offset outward along normal
                float planeDist = Vector3.Dot(onPlane - matched.transform.position, wallNormal);
                onPlane -= wallNormal * planeDist;
                resolvedPos = onPlane + wallNormal * standOffMeters;
                resolvedNormal = wallNormal;
                return true;
            }

            // Fallback: nearest wall within 1.2 m (handles re-scanned rooms with new anchor UUIDs)
            MRUKAnchor near = FindBestWall(room.WallAnchors, fallbackWorldPos, fallbackWorldNormal, NearestWallFallbackMeters);
            if (near != null)
            {
                Vector3 wallNormal = GetInwardWallNormal(near, fallbackWorldPos);
                float distToPlane = Vector3.Dot(fallbackWorldPos - near.transform.position, wallNormal);
                Vector3 projected = fallbackWorldPos - wallNormal * distToPlane;
                resolvedPos = projected + wallNormal * standOffMeters;
                resolvedNormal = wallNormal;
                return true;
            }

            return false;
        }

        private static MRUKAnchor FindBestWall(List<MRUKAnchor> walls, Vector3 worldPos, Vector3 desiredNormal, float maxDist)
        {
            MRUKAnchor best = null;
            float bestScore = float.MaxValue;
            Vector3 dn = desiredNormal.sqrMagnitude > 0.0001f ? desiredNormal.normalized : Vector3.zero;

            for (int i = 0; i < walls.Count; i++)
            {
                var wall = walls[i];
                if (wall == null) continue;
                Vector3 wallN = GetInwardWallNormal(wall, worldPos);
                float dist = Mathf.Abs(Vector3.Dot(worldPos - wall.transform.position, wallN));
                if (dist > maxDist) continue;

                // Prefer parallel wall normals when available
                float alignPenalty = dn.sqrMagnitude > 0.1f ? (1f - Mathf.Clamp01(Vector3.Dot(wallN, dn))) * 0.8f : 0f;
                float score = dist + alignPenalty;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = wall;
                }
            }
            return best;
        }

        private static Vector3 GetInwardWallNormal(MRUKAnchor wall, Vector3 refWorldPos)
        {
            Vector3 n = wall.transform.forward;
            // MRUK walls face +Z into the room; guard if reference lies slightly behind
            if (Vector3.Dot(refWorldPos - wall.transform.position, n) < -0.5f)
            {
                n = -n;
            }
            return n.normalized;
        }
    }
}
