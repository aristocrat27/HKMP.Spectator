using System;
using System.Collections;
using System.Collections.Generic;
using GlobalEnums;
using HKMP.Spectator.Settings;
using MapChanger;
using MapChanger.Defs;
using MapChanger.MonoBehaviours;
using MapChanger.Map;
using UnityEngine;

namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorController
    {
        private readonly List<SpectatorBookmarkMapPin> _bookmarkMapPins =
            new List<SpectatorBookmarkMapPin>();
        private GameMap _openMap;
        private bool _quickMap;
        private MapZone _mapZone;
        private Sprite _bookmarkPinSprite;
        private Coroutine _bookmarkPinBuildCoroutine;

        private int _activePinCount;
        private SpectatorBookmarkMapPin _hoverPin;
        private Vector3 _lastPointer;
        private Matrix4x4 _lastProjection;
        private int _pinCycle;
        private int _lastHitCount;
        private readonly List<SpectatorBookmarkMapPin> _hits = new();

        private sealed class SpectatorMapMode : MapMode
        {
            public override string Mod => "HKMP.Spectator";
            public override string ModeName => "Camera pins";
        }

        private static void RegisterMapMode()
        {
            if (!ModeManager.HasModes()) ModeManager.AddModes(new[] { new SpectatorMapMode() });
        }

        private void SubscribeToMapChanger()
        {
            On.GameManager.FindTransitionPoint += FindPinEntry;
            On.HeroController.CanQuickMap += CanUseSpectatorQuickMap;
            On.HeroController.CanOpenInventory += CanOpenSpectatorMap;
            Events.OnEnterGame += RegisterMapMode;
            Events.OnQuitToMenu += ResetMapPins;
            Events.OnWorldMap += OnSpectatorWorldMapOpened;
            Events.OnQuickMap += OnSpectatorQuickMapOpened;
            Events.OnCloseMap += OnSpectatorMapClosed;
        }

        private void UnsubscribeFromMapChanger()
        {
            On.GameManager.FindTransitionPoint -= FindPinEntry;
            On.HeroController.CanQuickMap -= CanUseSpectatorQuickMap;
            On.HeroController.CanOpenInventory -= CanOpenSpectatorMap;
            Events.OnEnterGame -= RegisterMapMode;
            Events.OnQuitToMenu -= ResetMapPins;
            Events.OnWorldMap -= OnSpectatorWorldMapOpened;
            Events.OnQuickMap -= OnSpectatorQuickMapOpened;
            Events.OnCloseMap -= OnSpectatorMapClosed;
            ResetMapPins();
            if (_bookmarkPinSprite != null)
            {
                Texture2D texture = _bookmarkPinSprite.texture;
                UnityEngine.Object.Destroy(_bookmarkPinSprite);
                if (texture != null)
                {
                    UnityEngine.Object.Destroy(texture);
                }
                _bookmarkPinSprite = null;
            }
        }

        private bool CanUseSpectatorQuickMap(On.HeroController.orig_CanQuickMap orig, HeroController hero)
        {
            if (_queuedPin != null) return false;
            return CanCheckMapInput(hero) ? CheckNativeMapInput(hero, orig, null) : orig(hero);
        }

        private bool CanOpenSpectatorMap(On.HeroController.orig_CanOpenInventory orig, HeroController hero)
        {
            if (_queuedPin != null) return false;
            return CanCheckMapInput(hero) ? CheckNativeMapInput(hero, null, orig) : orig(hero);
        }

        private bool CanCheckMapInput(HeroController hero)
        {
            return _spectating && !_roundDeathSpectator && !_followingTarget && !_transitionInProgress &&
                   !_externalSceneTransitionInProgress && !_exitRespawnSequenceRunning && !_destroying &&
                   hero != null && hero == HeroController.instance && hero.cState != null &&
                   !hero.cState.dead && !SpectatorChatInputHook.IsChatInputOpen;
        }

        private static bool CheckNativeMapInput(HeroController hero, On.HeroController.orig_CanQuickMap quick,
            On.HeroController.orig_CanOpenInventory inventory)
        {
            bool relinquished = hero.controlReqlinquished;
            bool accepting = hero.acceptingInput;
            ActorStates state = hero.hero_state;
            bool grounded = hero.cState.onGround;
            try
            {
                hero.controlReqlinquished = false;
                hero.acceptingInput = true;
                hero.cState.onGround = true;
                if (state == ActorStates.no_input || state == ActorStates.airborne)
                    hero.hero_state = ActorStates.idle;
                return quick != null ? quick(hero) : inventory(hero);
            }
            finally
            {
                hero.cState.onGround = grounded;
                hero.hero_state = state;
                hero.acceptingInput = accepting;
                hero.controlReqlinquished = relinquished;
            }
        }

        private void OnSpectatorWorldMapOpened(GameMap gameMap)
        {
            ScheduleBookmarkMapPins(gameMap, false, MapZone.NONE);
        }

        private void OnSpectatorQuickMapOpened(GameMap gameMap, MapZone mapZone)
        {
            ScheduleBookmarkMapPins(gameMap, true, mapZone);
        }

        private void OnSpectatorMapClosed(GameMap gameMap)
        {
            CancelPendingBookmarkMapPins();
            ClearBookmarkMapPins();
            _openMap = null;
            _quickMap = false;
        }

        private GameMap _pinOwner;

        private void ResetMapPins()
        {
            CancelPendingBookmarkMapPins();
            ClearBookmarkMapPins();
            _pinOwner = null;
            foreach (var pin in _bookmarkMapPins)
                if (pin != null) UnityEngine.Object.Destroy(pin.gameObject);
            _bookmarkMapPins.Clear();
            _openMap = null;
            _quickMap = false;
        }

        private void ScheduleBookmarkMapPins(GameMap gameMap, bool quickMap, MapZone mapZone)
        {
            if (_pinOwner != gameMap) ResetMapPins();
            _pinOwner = gameMap;
            CancelPendingBookmarkMapPins();
            ClearBookmarkMapPins();
            _openMap = gameMap;
            _quickMap = quickMap;
            _mapZone = mapZone;
            if (gameMap == null || !CanTravelToPin)
            {
                return;
            }

            _bookmarkPinBuildCoroutine = StartCoroutine(
                CreateBookmarkMapPinsAfterMapReady(gameMap, quickMap, mapZone));
        }

        private IEnumerator CreateBookmarkMapPinsAfterMapReady(
            GameMap gameMap,
            bool quickMap,
            MapZone mapZone)
        {
            yield return null;
            var points = Spectator.GlobalSettings?.CameraBookmarks;
            if (points != null && BuiltInObjects.MappedRooms != null)
            {
                string current = SafeCurrentScene();
                for (int i = points.Count - 1; i >= 0; i--)
                {
                    if (gameMap == null || !CanTravelToPin ||
                        !(quickMap ? States.QuickMapOpen : States.WorldMapOpen)) break;
                    var point = points[i];
                    if (!TryProjectPin(point, quickMap, mapZone, out var position)) continue;
                    var pin = RentMapPin(gameMap);
                    pin.Bookmark = point;
                    pin.MapPosition = position;
                    pin.Tint = point.InRoom(current) ? new Vector4(0.54f, 0.86f, 1f, 1f) :
                        new Vector4(1f, 0.69f, 0.32f, 1f);
                    pin.Highlight(false);
                    pin.MainUpdate();
                    _lastProjection = default;
                    if (_activePinCount % 12 == 0) yield return null;
                }
            }
            _bookmarkPinBuildCoroutine = null;
        }

        private static bool TryProjectPin(SpectatorCameraBookmark point, bool quick, MapZone zone,
            out IMapPosition position)
        {
            position = null;
            if (point == null || !point.Valid || quick && Finder.GetMapZone(point.SceneName) != zone) return false;
            var mapped = Finder.GetMappedScene(point.SceneName);
            if (string.IsNullOrEmpty(mapped) || !BuiltInObjects.MappedRooms.TryGetValue(mapped, out var room) ||
                room == null || !Finder.TryGetTileMapDef(mapped, out var tile) ||
                tile.Width <= 0 || tile.Height <= 0) return false;

            position = new WorldMapPosition(new MapLocation
            {
                MappedScene = mapped, X = point.X, Y = point.Y
            });
            return IsFinite(position.X) && IsFinite(position.Y);
        }

        private SpectatorBookmarkMapPin RentMapPin(GameMap map)
        {
            int index = _activePinCount++;
            if (index < _bookmarkMapPins.Count && _bookmarkMapPins[index] != null)
                return _bookmarkMapPins[index];

            var root = new GameObject("[HKMP.Spectator] Camera pin");
            root.transform.SetParent(map.transform, false);
            var pin = root.AddComponent<SpectatorBookmarkMapPin>();
            pin.Initialize();
            pin.Size = 0.58f;
            pin.ActiveModifiers.Clear();
            pin.SnapPosition = false;
            if (_bookmarkPinSprite == null) _bookmarkPinSprite = BookmarkPinIcon.Create();
            pin.Sprite = _bookmarkPinSprite;
            if (index == _bookmarkMapPins.Count) _bookmarkMapPins.Add(pin);
            else _bookmarkMapPins[index] = pin;
            return pin;
        }

        private void CancelPendingBookmarkMapPins()
        {
            if (_bookmarkPinBuildCoroutine == null) return;
            StopCoroutine(_bookmarkPinBuildCoroutine);
            _bookmarkPinBuildCoroutine = null;
        }

        private void ClearBookmarkMapPins()
        {
            for (int i = 0; i < _activePinCount && i < _bookmarkMapPins.Count; i++)
            {
                var pin = _bookmarkMapPins[i];
                if (pin == null) continue;
                pin.gameObject.SetActive(false);
                pin.Bookmark = null;
            }
            _activePinCount = _pinCycle = 0;
            _hits.Clear();
            _hoverPin = null;
            _lastProjection = default;
            if (_mapHintPanel != null) _mapHintPanel.Visibility = Show(false);
        }

        private void UpdatePinPointer()
        {
            if (_activePinCount == 0 || _openMap == null || !CanTravelToPin ||
                GameCameras.instance == null) return;
            Camera camera = GameCameras.instance.hudCamera;
            if (camera == null) return;
            Vector3 mouse = Input.mousePosition;
            bool click = Input.GetMouseButtonDown(0);
            bool cycle = Input.GetMouseButtonDown(1);
            bool remove = Input.GetKeyDown(KeyCode.Delete);
            var projection = camera.projectionMatrix * camera.worldToCameraMatrix * _openMap.transform.localToWorldMatrix;
            if (!click && !cycle && !remove && mouse == _lastPointer && projection == _lastProjection) return;
            _lastProjection = projection;
            if ((_lastPointer - mouse).sqrMagnitude > 9f) _pinCycle = 0;
            _lastPointer = mouse;
            _hits.Clear();

            if (UnityEngine.EventSystems.EventSystem.current?.IsPointerOverGameObject() != true)
            {
                float radius = Mathf.Max(10f, UnityEngine.Screen.height * 0.018f);
                float best = radius * radius;
                for (int i = 0; i < _activePinCount; i++)
                {
                    var pin = _bookmarkMapPins[i];
                    if (pin == null || !pin.isActiveAndEnabled) continue;
                    var center = camera.WorldToScreenPoint(pin.transform.TransformPoint(0f, 0.66f, 0f));
                    float distance = ((Vector2)(center - mouse)).sqrMagnitude;
                    if (center.z <= 0 || distance > radius * radius) continue;
                    if (distance < best)
                    {
                        best = distance;
                        _hits.Insert(0, pin);
                    }
                    else _hits.Add(pin);
                }
            }

            if (cycle) _pinCycle++;
            var selected = _hits.Count == 0 ? null : _hits[_pinCycle % _hits.Count];
            if (selected != _hoverPin || cycle || _lastHitCount != _hits.Count)
            {
                if (_hoverPin != null) _hoverPin.Highlight(false);
                _hoverPin = selected;
                _lastHitCount = _hits.Count;
                _mapHintPanel.Visibility = Show(selected != null);
                if (selected != null)
                {
                    selected.Highlight(true);
                    var point = selected.Bookmark;
                    string label = string.IsNullOrWhiteSpace(point.Label) ? "Pin" : LimitOneLine(point.Label, 18);
                    _mapHint.Text = label + "   •   " + LimitOneLine(point.SceneName, 28) +
                        $"   ({point.X:0}, {point.Y:0})";
                    _mapActions.Text = "LMB  Jump" +
                        (_hits.Count > 1 ? $"      RMB  Cycle  {_pinCycle % _hits.Count + 1}/{_hits.Count}" : "") +
                        "      Del  Remove";
                }
            }
            if (selected == null || _queuedPin != null || SpectatorChatInputHook.IsChatInputOpen) return;
            if (click) TeleportToBookmark(selected.Bookmark);
            else if (remove && !cycle && Spectator.GlobalSettings?.CameraBookmarks?.Remove(selected.Bookmark) == true)
                BookmarksChanged();
        }
    }

    internal sealed class SpectatorBookmarkMapPin : Pin
    {
        internal SpectatorCameraBookmark Bookmark;
        internal Vector4 Tint;

        internal void Highlight(bool active)
        {
            Color = active ? new Vector4(1f, 1f, 1f, 1f) : Tint;

            Sr.transform.localScale = active ? Vector3.one * 1.36f : Vector3.one;
            Sr.sortingOrder = active ? 501 : 500;
        }
    }
}
