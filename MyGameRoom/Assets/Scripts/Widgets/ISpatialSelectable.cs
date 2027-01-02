using UnityEngine;

namespace CineHDMI.Widgets
{
    public enum SpatialSelectableKind
    {
        None = 0,
        PictureFrame = 1,
        RoomLight = 2,
        ClockWidget = 3,
        BatteryWidget = 4
    }

    /// <summary>
    /// F-015: Common interface implemented by Picture Frames, Room Lights (Orb/Stick/Puck),
    /// Clock Widget, and Battery Widget so selection-only floating orbs and contextual
    /// inspector controls behave identically everywhere in My Cave.
    /// </summary>
    public interface ISpatialSelectable
    {
        SpatialSelectableKind SelectableKind { get; }
        string SelectedItemId { get; }
        string SelectedDisplayName { get; }
        Vector3 GetSelectionAnchorPosition();
        Vector3 GetSelectionFacingNormal();
        void Deselect();
        void StartMoveSelected();
        void StartSnapToWallSelected();
        void DeleteSelected();
    }
}
