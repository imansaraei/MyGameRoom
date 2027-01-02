using System.Collections.Generic;
using CineHDMI.Ambilight;
using CineHDMI.Core;
using CineHDMI.Frames;
using CineHDMI.Widgets;
using UnityEngine;

namespace CineHDMI.UI
{
    /// <summary>
    /// F-004 & F-015: Selection-only floating orb bar that appears directly below whichever
    /// Frame, Light (Orb / Stick / Puck), Clock, or Battery widget the user clicked.
    /// Strict design rule: ONLY the main Cinema Screen has permanent orbs underneath.
    /// </summary>
    public sealed class ContextualWidgetOverlay : MonoBehaviour
    {
        [SerializeField] private SettingsStore settingsStore;
        [SerializeField] private PictureFrameManager frameManager;
        [SerializeField] private RoomLightManager lightManager;
        [SerializeField] private RoomWidgetManager widgetManager;
        [SerializeField] private SettingsPanelController settingsPanelController;
        [SerializeField] private PowerTelemetryReader powerTelemetry;
        [SerializeField] private Shader bubbleShader;

        private FloatingOrbBar _orbBar;
        private ISpatialSelectable _active;
        private float _dragStartFloat;

        public bool HasActiveSelection => _active != null;

        private void Awake()
        {
            if (settingsStore == null) settingsStore = FindFirstObjectByType<SettingsStore>();
            if (frameManager == null) frameManager = FindFirstObjectByType<PictureFrameManager>();
            if (lightManager == null) lightManager = FindFirstObjectByType<RoomLightManager>();
            if (widgetManager == null) widgetManager = FindFirstObjectByType<RoomWidgetManager>();
            if (settingsPanelController == null) settingsPanelController = FindFirstObjectByType<SettingsPanelController>();
            if (powerTelemetry == null) powerTelemetry = FindFirstObjectByType<PowerTelemetryReader>();

            var barGo = new GameObject("SelectionOrbBar");
            barGo.transform.SetParent(transform, false);
            _orbBar = barGo.AddComponent<FloatingOrbBar>();
            if (bubbleShader != null) _orbBar.SetBubbleShader(bubbleShader);
            barGo.SetActive(false);
        }

        private void OnEnable()
        {
            if (frameManager != null) frameManager.OnSpatialSelected += HandleSelected;
            if (lightManager != null) lightManager.OnSpatialSelected += HandleSelected;
            if (widgetManager != null) widgetManager.OnSpatialSelected += HandleSelected;
        }

        private void OnDisable()
        {
            if (frameManager != null) frameManager.OnSpatialSelected -= HandleSelected;
            if (lightManager != null) lightManager.OnSpatialSelected -= HandleSelected;
            if (widgetManager != null) widgetManager.OnSpatialSelected -= HandleSelected;
        }

        private void HandleSelected(ISpatialSelectable sel)
        {
            if (sel == null) { ClearSelection(); return; }
            if (_active != null && !ReferenceEquals(_active, sel))
            {
                _active.Deselect();
            }
            _active = sel;
            RebuildOrbs();
        }

        public void ClearSelection()
        {
            if (_active != null)
            {
                _active.Deselect();
                _active = null;
            }
            if (_orbBar != null) _orbBar.gameObject.SetActive(false);
        }

        private void RebuildOrbs()
        {
            if (_active == null || _orbBar == null) return;
            var defs = new List<FloatingOrbDef>(7);

            switch (_active.SelectableKind)
            {
                case SpatialSelectableKind.PictureFrame:
                {
                    WallPictureFrame f = frameManager != null ? frameManager.GetSelectedFrame() : null;
                    if (f == null) { ClearSelection(); return; }
                    defs.Add(new FloatingOrbDef { id = "prev", icon = OrbIconKind.Prev, tooltip = "Previous Photo", onClick = () => frameManager.CyclePhotoForSelected(-1) });
                    defs.Add(new FloatingOrbDef { id = "next", icon = OrbIconKind.Next, tooltip = "Next Photo", onClick = () => frameManager.CyclePhotoForSelected(1) });
                    defs.Add(new FloatingOrbDef
                    {
                        id = "resize", icon = OrbIconKind.Resize, tooltip = "Resize Frame (Up/Down)", isContinuousDrag = true,
                        onDragStart = _ => { var cf = frameManager.GetSelectedFrame(); _dragStartFloat = cf != null ? cf.widthMeters : 0.65f; },
                        onDragUpdate = (delta, commit) =>
                        {
                            var cf = frameManager.GetSelectedFrame(); if (cf == null) return "";
                            cf.widthMeters = Mathf.Clamp(_dragStartFloat + delta.y * 2.4f, 0.25f, 2.40f);
                            settingsStore?.NotifyChanged(immediateSave: commit);
                            frameManager.SyncVisualsFromSettings();
                            return $"Width: {cf.widthMeters:F2} m";
                        }
                    });
                    defs.Add(new FloatingOrbDef { id = "move", icon = OrbIconKind.Move, tooltip = "Move / Re-hang", onClick = () => frameManager.StartMoveSelected() });
                    defs.Add(new FloatingOrbDef { id = "snap", icon = OrbIconKind.SnapWall, tooltip = "Snap to Wall", onClick = () => frameManager.StartSnapToWallSelected() });
                    defs.Add(new FloatingOrbDef
                    {
                        id = "dist", icon = OrbIconKind.Distance, tooltip = "Wall Distance (Left/Right)", isContinuousDrag = true,
                        onDragStart = _ => { var cf = frameManager.GetSelectedFrame(); _dragStartFloat = cf != null ? cf.wallOffsetMeters : 0f; },
                        onDragUpdate = (delta, commit) =>
                        {
                            var cf = frameManager.GetSelectedFrame(); if (cf == null) return "";
                            cf.wallOffsetMeters = Mathf.Clamp(_dragStartFloat + delta.x * 0.45f, -0.05f, 0.30f);
                            settingsStore?.NotifyChanged(immediateSave: commit);
                            frameManager.SyncVisualsFromSettings();
                            return $"Standoff: {cf.wallOffsetMeters * 100f:0.0} cm";
                        }
                    });
                    defs.Add(new FloatingOrbDef { id = "more", icon = OrbIconKind.Toggle, tooltip = "More Options", onClick = () => { settingsPanelController?.SetOpen(true); settingsPanelController?.SelectTab(4); } });
                    defs.Add(new FloatingOrbDef { id = "close", icon = OrbIconKind.CloseX, tooltip = "Deselect", isDestructiveRedHover = true, onClick = ClearSelection });
                    break;
                }
                case SpatialSelectableKind.RoomLight:
                {
                    CustomRoomLight lamp = lightManager != null ? lightManager.GetSelectedCustomLight() : null;
                    if (lamp == null) { ClearSelection(); return; }
                    defs.Add(new FloatingOrbDef { id = "move", icon = OrbIconKind.Move, tooltip = "Move Fixture", onClick = () => lightManager.StartMoveSelected() });
                    if (lamp.style == 1)
                    {
                        defs.Add(new FloatingOrbDef { id = "orient", icon = OrbIconKind.Toggle, tooltip = "Horizontal / Vertical", onClick = () => lightManager.ToggleStickOrientation(lamp.id) });
                    }
                    else
                    {
                        defs.Add(new FloatingOrbDef { id = "link", icon = OrbIconKind.SnapWall, tooltip = "Link Screen Point", onClick = () => lightManager.StartPickScreenPoint(lamp.id) });
                    }
                    defs.Add(new FloatingOrbDef
                    {
                        id = "throw", icon = OrbIconKind.Distance, tooltip = "Throw Distance (Left/Right)", isContinuousDrag = true,
                        onDragStart = _ => { var cl = lightManager.GetSelectedCustomLight(); _dragStartFloat = cl != null ? cl.throwRange : 3.2f; },
                        onDragUpdate = (delta, commit) =>
                        {
                            var cl = lightManager.GetSelectedCustomLight(); if (cl == null) return "";
                            cl.throwRange = Mathf.Clamp(_dragStartFloat + delta.x * 8f, 0f, 8f);
                            settingsStore?.NotifyChanged(immediateSave: commit);
                            return $"Throw: {cl.throwRange:F1} m";
                        }
                    });
                    defs.Add(new FloatingOrbDef
                    {
                        id = "glow", icon = OrbIconKind.Resize, tooltip = "Glow (Up/Down)", isContinuousDrag = true,
                        onDragStart = _ => { var cl = lightManager.GetSelectedCustomLight(); _dragStartFloat = cl != null ? cl.glowIntensity : 1.3f; },
                        onDragUpdate = (delta, commit) =>
                        {
                            var cl = lightManager.GetSelectedCustomLight(); if (cl == null) return "";
                            cl.glowIntensity = Mathf.Clamp(_dragStartFloat + delta.y * 4f, 0f, 3f);
                            settingsStore?.NotifyChanged(immediateSave: commit);
                            return $"Glow: {cl.glowIntensity:F2}";
                        }
                    });
                    defs.Add(new FloatingOrbDef { id = "more", icon = OrbIconKind.Toggle, tooltip = "More Options", onClick = () => { settingsPanelController?.SetOpen(true); settingsPanelController?.SelectTab(3); } });
                    defs.Add(new FloatingOrbDef { id = "close", icon = OrbIconKind.CloseX, tooltip = "Deselect", isDestructiveRedHover = true, onClick = ClearSelection });
                    break;
                }
                case SpatialSelectableKind.ClockWidget:
                case SpatialSelectableKind.BatteryWidget:
                {
                    RoomWidgetData w = widgetManager != null ? widgetManager.GetSelectedWidget() : null;
                    if (w == null) { ClearSelection(); return; }
                    defs.Add(new FloatingOrbDef
                    {
                        id = "resize", icon = OrbIconKind.Resize, tooltip = "Resize Widget (Up/Down)", isContinuousDrag = true,
                        onDragStart = _ => { var cw = widgetManager.GetSelectedWidget(); _dragStartFloat = cw != null ? cw.scale : 1f; },
                        onDragUpdate = (delta, commit) =>
                        {
                            var cw = widgetManager.GetSelectedWidget(); if (cw == null) return "";
                            cw.scale = Mathf.Clamp(_dragStartFloat + delta.y * 3f, 0.55f, 2.2f);
                            settingsStore?.NotifyChanged(immediateSave: commit);
                            widgetManager.SyncVisualsFromSettings();
                            return $"Scale: {cw.scale:F2}x";
                        }
                    });
                    defs.Add(new FloatingOrbDef { id = "move", icon = OrbIconKind.Move, tooltip = "Move Widget", onClick = () => widgetManager.StartMoveSelected() });
                    if (w.widgetType == 0)
                    {
                        defs.Add(new FloatingOrbDef
                        {
                            id = "sec", icon = OrbIconKind.Toggle, tooltip = "Show / Hide Seconds",
                            onClick = () => { w.showSeconds = !w.showSeconds; settingsStore?.NotifyChanged(immediateSave: true); }
                        });
                    }
                    else
                    {
                        defs.Add(new FloatingOrbDef
                        {
                            id = "refresh", icon = OrbIconKind.Toggle, tooltip = "Refresh Battery",
                            onClick = () => powerTelemetry?.SampleNow()
                        });
                    }
                    defs.Add(new FloatingOrbDef { id = "close", icon = OrbIconKind.CloseX, tooltip = "Deselect", isDestructiveRedHover = true, onClick = ClearSelection });
                    break;
                }
            }

            _orbBar.SetOrbs(defs);
            _orbBar.gameObject.SetActive(defs.Count > 0);
        }

        private void LateUpdate()
        {
            if (_active == null || _orbBar == null) return;
            if (string.IsNullOrEmpty(_active.SelectedItemId))
            {
                ClearSelection();
                return;
            }
            Vector3 pos = _active.GetSelectionAnchorPosition();
            Camera cam = Camera.main;
            if (cam != null)
            {
                Vector3 toCam = cam.transform.position - pos;
                float dist = Mathf.Max(0.25f, toCam.magnitude);
                Vector3 dirToCam = toCam / dist;

                // Smart anchor lift: floor/wall lights float clearly above the fixture; frames/widgets offset toward user
                if (_active.SelectableKind == SpatialSelectableKind.RoomLight)
                {
                    pos += Vector3.up * 0.15f + dirToCam * 0.06f;
                }
                else
                {
                    pos += dirToCam * 0.04f;
                }

                // Always billboard directly toward the player's eyes regardless of wall or floor angle
                _orbBar.transform.rotation = Quaternion.LookRotation(-dirToCam, Vector3.up);

                // Distance-aware scaling so far-away frames/lights stay large and readable
                float targetScale = Mathf.Clamp(dist / 1.15f, 0.90f, 2.65f);
                _orbBar.transform.localScale = Vector3.Lerp(_orbBar.transform.localScale, Vector3.one * targetScale, 1f - Mathf.Exp(-14f * Time.unscaledDeltaTime));
            }
            _orbBar.transform.position = Vector3.Lerp(_orbBar.transform.position, pos, 1f - Mathf.Exp(-14f * Time.unscaledDeltaTime));
        }

        public void ProcessPointer(
            Ray ray,
            bool hasRay,
            Vector3 pointerOrigin,
            bool selectDown,
            bool selectHeld,
            bool blocked,
            out bool hitOrb,
            out Vector3 hitPoint)
        {
            hitOrb = false;
            hitPoint = Vector3.zero;
            if (_active == null || _orbBar == null || !_orbBar.gameObject.activeInHierarchy) return;
            _orbBar.ProcessPointer(ray, hasRay, pointerOrigin, selectDown, selectHeld, blocked, out hitOrb, out hitPoint);
        }
    }
}
