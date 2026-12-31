using System.Collections.Generic;
using Hkmp.Api.Client;
using Hkmp.Api.Server;
using Modding;
using Modding.Menu.Config;
using Satchel.BetterMenus;
using UnityEngine;
using HKMP.Spectator.Client;
using HKMP.Spectator.Server;
using HKMP.Spectator.Settings;
using HKMP.Spectator.Shared;

namespace HKMP.Spectator
{
    public sealed class Spectator : Mod, IGlobalSettings<SpectatorGlobalSettings>, ICustomMenuMod
    {
        internal static readonly string ReleaseVersion = typeof(Spectator).Assembly.GetName().Version.ToString();
        public static SpectatorGlobalSettings GlobalSettings;
        private Menu _settingsMenu;
        private HorizontalOption _exitLockOption;
        private HorizontalOption _targetInfoOption;

        public Spectator() : base("HKMP.Spectator") { }

        public override string GetVersion() => ReleaseVersion;

        public void OnLoadGlobal(SpectatorGlobalSettings settings)
        {
            GlobalSettings = settings ?? new SpectatorGlobalSettings();
            GlobalSettings.Normalize();
        }

        public SpectatorGlobalSettings OnSaveGlobal()
        {
            GlobalSettings ??= new SpectatorGlobalSettings();
            GlobalSettings.Normalize();
            return GlobalSettings;
        }

        public bool ToggleButtonInsideMenu => false;

        public MenuScreen GetMenuScreen(MenuScreen modListMenu, ModToggleDelegates? toggleDelegates)
        {
            GlobalSettings ??= new SpectatorGlobalSettings();
            if (_settingsMenu == null)
            {
                _targetInfoOption = new HorizontalOption(
                    "Target Info", "Show masks and Soul to everyone following a player.",
                    new[] { "Off", "On" },
                    value => SetPolicy(value == 1 ? ServerPolicyAction.ShowTargetInfo : ServerPolicyAction.HideTargetInfo),
                    () => (SpectatorClientAddon.Connected ? SpectatorClientAddon.AllowTargetHud : GlobalSettings.AllowTargetHud) ? 1 : 0);
                _exitLockOption = new HorizontalOption(
                    "Lock Spectator Exit", "Block manual exit for all spectators.",
                    new[] { "Off", "On" },
                    value => SetPolicy(value == 1 ? ServerPolicyAction.Lock : ServerPolicyAction.Unlock),
                    () => (SpectatorClientAddon.Connected ? SpectatorClientAddon.ExitLocked : GlobalSettings.LockSpectatorExit) ? 1 : 0);

                _settingsMenu = new Menu("HKMP.Spectator", new Element[]
                {
                    new HorizontalOption("Camera Speed", "Free camera movement speed.",
                        new[] { "Slow", "Normal", "Fast", "Very Fast", "Extreme" },
                        value => GlobalSettings.CameraSpeedPreset = value, () => GlobalSettings.CameraSpeedPreset),
                    new HorizontalOption("Acceleration", "Speed boost while Fast Camera is held.",
                        new[] { "1.5x", "2x", "2.5x", "3x" },
                        value => GlobalSettings.CameraAccelerationPreset = value, () => GlobalSettings.CameraAccelerationPreset),
                    new HorizontalOption("Camera Smoothing", "Camera movement response.",
                        new[] { "Very Smooth", "Smooth", "Balanced", "Responsive" },
                        value => GlobalSettings.CameraSmoothingPreset = value, () => GlobalSettings.CameraSmoothingPreset),
                    new HorizontalOption("Soul Display", "Show the followed player's MP or available spell casts.",
                        new[] { "MP", "Casts" },
                        value => GlobalSettings.ShowSpellCasts = value == 1, () => GlobalSettings.ShowSpellCasts ? 1 : 0),
                    _targetInfoOption,
                    _exitLockOption,
                    new MenuRow(new List<Element> { new KeyBind("Cinema Mode", GlobalSettings.KeyBinds.ToggleCinemaMode) },
                        "SpectatorCinemaBinding"),
                    new MenuRow(new List<Element> { new KeyBind("Save Camera Point", GlobalSettings.KeyBinds.AddCameraBookmark) },
                        "SpectatorBookmarkBinding"),
                    new MenuRow(new List<Element> { new KeyBind("Fast Camera", GlobalSettings.KeyBinds.FastCamera) },
                        "SpectatorFastCameraBinding")
                });
            }

            var screen = _settingsMenu.GetMenuScreen(modListMenu);
            if (screen.GetComponent<ServerPolicyMenu>() == null)
            {
                float rowWidth = HorizontalOptionStyle.VanillaStyle.Size.Delta.x;
                foreach (var key in screen.GetComponentsInChildren<MappableKey>(true))
                {
                    var row = (RectTransform)key.transform;
                    row.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, rowWidth);
                }

                screen.gameObject.AddComponent<ServerPolicyMenu>().Bind(_targetInfoOption, _exitLockOption);
            }
            return screen;
        }

        private static void SetPolicy(ServerPolicyAction action)
        {
            if (SpectatorClientAddon.Connected) SpectatorClientAddon.RequestPolicy(action);
            else SpectatorServerAddon.SetLocalPolicy(action);
        }

        public override void Initialize(Dictionary<string, Dictionary<string, GameObject>> preloadedObjects)
        {
            GlobalSettings ??= new SpectatorGlobalSettings();
            GlobalSettings.Normalize();
            ClientAddon.RegisterAddon(new SpectatorClientAddon());
            ServerAddon.RegisterAddon(new SpectatorServerAddon());
            Log("HKMP.Spectator initialized.");
        }
    }
}
