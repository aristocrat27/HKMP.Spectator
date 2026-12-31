using InControl;

namespace HKMP.Spectator.Settings
{
    public sealed class SpectatorKeybinds : PlayerActionSet
    {
        public PlayerAction ToggleCinemaMode;
        public PlayerAction AddCameraBookmark;
        public PlayerAction FastCamera;

        public SpectatorKeybinds()
        {
            EnsureActions();
        }

        public void EnsureActions()
        {
            if (ToggleCinemaMode == null)
            {
                ToggleCinemaMode = CreateAction("ToggleCinemaMode", Key.H);
            }

            if (AddCameraBookmark == null)
            {
                AddCameraBookmark = CreateAction("AddCameraBookmark", Key.B);
            }

            if (FastCamera == null)
            {
                FastCamera = CreateAction("FastCamera", Key.LeftShift);
            }
        }

        private PlayerAction CreateAction(string actionName, Key defaultKey)
        {
            PlayerAction action = CreatePlayerAction(actionName);
            action.AddDefaultBinding(defaultKey);
            return action;
        }
    }
}
