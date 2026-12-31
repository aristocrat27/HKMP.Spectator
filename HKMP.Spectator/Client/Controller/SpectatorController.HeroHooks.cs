using System;
using System.Collections;
using GlobalEnums;
using HKMP.Spectator.UI;
using Modding;
using UnityEngine;
namespace HKMP.Spectator.Client
{
    internal sealed partial class SpectatorController
    {
        private static bool TryRestoreHeroVisibility(HeroController hero)
        {
            var state = hero.cState;
            if (state != null && (state.dead || state.hazardDeath || state.hazardRespawning ||
                                  state.transitioning || state.shadowDashing)) return false;

            var renderer = hero.GetComponent<MeshRenderer>();
            if (renderer == null) return false;
            renderer.forceRenderingOff = false;
            if (!renderer.enabled) hero.EnableRenderer();

            var sprite = hero.GetComponent<tk2dBaseSprite>();
            if (sprite != null && sprite.color.a <= 0f)
            {
                var tint = sprite.color;
                tint.a = 1f;
                sprite.color = tint;
            }
            return true;
        }

        private IEnumerator RestoreHeroControlWhenReady(
            HeroController hero,
            HeroVisualSnapshot snapshot,
            bool restoreRoundDeathState)
        {
            float deadline = Time.unscaledTime + HeroControlRestoreTimeout;
            float nextAttemptAt = 0f;
            bool controlRestored = false;
            while (!_spectating && !_destroying && hero != null && HeroController.instance == hero)
            {
                var manager = GameManager.instance;
                bool ready = manager == null || (!manager.isPaused && !manager.IsInSceneTransition &&
                                                !manager.IsLoadingSceneTransition);
                bool timedOut = Time.unscaledTime >= deadline;
                if (ready && !controlRestored && (timedOut || Time.unscaledTime >= nextAttemptAt))
                {
                    RestoreHeroControl(hero, snapshot, restoreRoundDeathState);
                    controlRestored = manager == null || manager.gameState == GameState.PLAYING;
                    nextAttemptAt = Time.unscaledTime + 0.1f;
                }
                else if (ready && controlRestored && TryRestoreHeroVisibility(hero))
                {
                    yield break;
                }

                if (timedOut)
                {
                    if (ready) TryRestoreHeroVisibility(hero);
                    yield break;
                }
                yield return null;
            }
        }

        private static void RestoreHeroControl(
            HeroController hero,
            HeroVisualSnapshot snapshot,
            bool restoreRoundDeathState)
        {
            if (hero == null)
            {
                return;
            }

            try
            {
                if (snapshot != null)
                {
                    snapshot.RestoreControl();
                }
                else
                {
                    hero.RegainControl();
                }

                if (restoreRoundDeathState)
                {
                    RestoreRoundDeathHeroState(hero);
                }
            }
            catch (Exception exception)
            {
                Modding.Logger.LogWarn(
                    "[HKMP.Spectator] Hero control restore attempt failed: " +
                    exception.Message);
            }
        }

        private static void RestoreRoundDeathHeroState(HeroController hero)
        {
            if (hero == null)
            {
                return;
            }

            if (hero.cState != null)
            {
                if (hero.cState.onConveyor ||
                    hero.cState.onConveyorV ||
                    hero.cState.inConveyorZone)
                {
                    ConveyorMovementHero conveyor =
                        hero.GetComponent<ConveyorMovementHero>();
                    if (conveyor != null)
                    {
                        conveyor.StopConveyorMove();
                    }

                    hero.cState.inConveyorZone = false;
                    hero.cState.onConveyor = false;
                    hero.cState.onConveyorV = false;
                }

                hero.cState.nearBench = false;
                hero.cState.superDashing = false;
                hero.cState.spellQuake = false;
            }

            hero.AffectedByGravity(true);
            hero.UnPause();
        }

        private void TryFadeSceneIn()
        {
            GameManager gameManager = GameManager.instance;
            if (gameManager == null)
            {
                return;
            }

            try
            {
                gameManager.FadeSceneIn();
            }
            catch (Exception ex)
            {
                Modding.Logger.LogWarn(
                    "[HKMP.Spectator] Could not finish the destination scene fade: " +
                    ex.Message);
            }
        }

        private void BeginCursorOverride()
        {
            if (!_cursorHookSubscribed)
            {
                ModHooks.CursorHook -= OnCursorHook;
                ModHooks.CursorHook += OnCursorHook;
                _cursorHookSubscribed = true;
            }

            ForceSpectatorCursorVisible();
        }

        private void EndCursorOverride()
        {
            if (!_cursorHookSubscribed)
            {
                return;
            }

            ModHooks.CursorHook -= OnCursorHook;
            _cursorHookSubscribed = false;
        }

        private void OnCursorHook()
        {
            ForceSpectatorCursorVisible();
        }

        private void ForceSpectatorCursorVisible()
        {
            if (!_spectating)
            {
                return;
            }

            if (Cursor.lockState != CursorLockMode.None) Cursor.lockState = CursorLockMode.None;
            if (!Cursor.visible) Cursor.visible = true;
        }

        private void SuppressSpectatorVignette()
        {
            HeroController hero = HeroController.instance;
            if (hero == null || hero.vignette == null)
            {
                return;
            }

            if (hero.vignette.gameObject.activeSelf)
            {
                hero.vignette.gameObject.SetActive(false);
            }
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (hasFocus)
            {
                ForceSpectatorCursorVisible();
            }
        }

        private void OnApplicationPause(bool paused)
        {
            if (!paused)
            {
                ForceSpectatorCursorVisible();
            }
        }

        private IEnumerator RestoreZoomSmoothly()
        {
            while (GameCameras.instance != null &&
                   GameCameras.instance.tk2dCam != null &&
                   Mathf.Abs(GameCameras.instance.tk2dCam.ZoomFactor - 1f) > 0.001f)
            {
                if (_spectating)
                {
                    yield break;
                }

                GameCameras.instance.tk2dCam.ZoomFactor = Mathf.Lerp(
                    GameCameras.instance.tk2dCam.ZoomFactor,
                    1f,
                    10f * Time.unscaledDeltaTime);
                yield return null;
            }

            if (!_spectating && GameCameras.instance != null &&
                GameCameras.instance.tk2dCam != null)
            {
                GameCameras.instance.tk2dCam.ZoomFactor = 1f;
            }
        }

        private void OnCameraControllerLateUpdate(
            On.CameraController.orig_LateUpdate orig,
            CameraController self)
        {
            if (_spectating &&
                !_transitionInProgress &&
                !_externalSceneTransitionInProgress &&
                GameCameras.instance != null &&
                GameCameras.instance.cameraController == self)
            {
                var target = CanUseNativeFollowCamera() ? LocalFollowTarget() : null;
                if (target != null)
                {
                    UpdateNativeFollowHero(target);
                    orig(self);
                    TryCompleteFollowLockFadeIfAttached(true);
                }

                return;
            }

            if (CameraOverrideActive &&
                !_transitionInProgress &&
                !_externalSceneTransitionInProgress)
            {
                return;
            }

            orig(self);
        }

        private void OnHeroControllerMove(
            On.HeroController.orig_Move orig,
            HeroController self,
            float moveDir)
        {
            if ((_spectating || _roundDeathLocked) &&
                self == HeroController.instance)
            {
                return;
            }

            orig(self, moveDir);
        }

        private void OnHeroControllerAttack(
            On.HeroController.orig_Attack orig,
            HeroController self,
            AttackDirection attackDirection)
        {
            if ((_spectating || _roundDeathLocked) &&
                self == HeroController.instance)
            {
                return;
            }

            orig(self, attackDirection);
        }

        private IEnumerator OnHeroControllerDie(
            On.HeroController.orig_Die orig,
            HeroController self)
        {
            if (self != null && self == HeroController.instance &&
                SpectatorClientAddon.TryInterceptRoundDeath())
            {
                _roundDeathLocked = true;
                _roundDeathControlSuppressedHero = null;

                PlayerData data = PlayerData.instance;
                int originalHealth = data != null ? data.health : -1;
                bool wasDead = self.cState != null && self.cState.dead;
                if (data != null && data.health <= 0)
                {
                    data.health = 1;
                    RefreshPlayerHealth();
                }

                if (self.cState != null)
                {
                    self.cState.dead = false;
                }

                float deadline = Time.unscaledTime + 6f;
                while (SpectatorClientAddon.IsRoundActive() &&
                       !SpectatorClientAddon.IsSuppressedRoundDeathResolved &&
                       Time.unscaledTime < deadline)
                {
                    yield return null;
                }

                if (!SpectatorClientAddon.WasSuppressedRoundDeathAccepted &&
                    SpectatorClientAddon.IsRoundActive())
                {
                    AbortRoundDeathSpectatingForNativeDeath();
                    SpectatorClientAddon.RejectSuppressedRoundDeath();
                    _roundDeathLocked = false;
                    _roundDeathControlSuppressedHero = null;
                    if (data != null && data == PlayerData.instance && originalHealth >= 0)
                    {
                        data.health = originalHealth;
                    }

                    if (self.cState != null)
                    {
                        self.cState.dead = wasDead;
                    }

                    yield return orig(self);
                    yield break;
                }

                SpectatorClientAddon.MarkSuppressedRoundDeathRestored();
                yield break;
            }

            yield return orig(self);
        }

        private static void RefreshPlayerHealth()
        {
            try
            {
                EventRegister.SendEvent("UPDATE HEALTH");
                PlayMakerFSM.BroadcastEvent("UPDATE HEALTH");
            }
            catch (Exception exception)
            {
                Modding.Logger.LogWarn(
                    "[HKMP.Spectator] Could not refresh health after suppressing round death: " +
                    exception.Message);
            }
        }

        private void OnHeroControllerTakeDamage(
            On.HeroController.orig_TakeDamage orig,
            HeroController self,
            GameObject source,
            CollisionSide damageSide,
            int damageAmount,
            int hazardType)
        {
            if ((_spectating || _roundDeathLocked) &&
                self == HeroController.instance)
            {
                return;
            }

            orig(self, source, damageSide, damageAmount, hazardType);
        }

        private void OnDestroy()
        {
            _destroying = true;
            Enemies.Dispose();
            UnsubscribeFromMapChanger();
            ReleaseRoundsTransitionScope();
            On.CameraController.LateUpdate -= OnCameraControllerLateUpdate;
            On.HeroController.Move -= OnHeroControllerMove;
            On.HeroController.Attack -= OnHeroControllerAttack;
            On.HeroController.TakeDamage -= OnHeroControllerTakeDamage;
            On.HeroController.Die -= OnHeroControllerDie;
            On.GameManager.BeginSceneTransition -= OnGameManagerBeginSceneTransition;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnUnitySceneLoaded;
            UnityEngine.SceneManagement.SceneManager.activeSceneChanged -= OnUnityActiveSceneChanged;
            SpectatorChatInputHook.Uninstall(this);
            EndCursorOverride();
            _visionOverride.Restore();
            _hudVisibility.Restore();
            UpdateFadeOverlay();
            _followTransitionArmed = false;
            ClearPendingTargetInfoPackets();
            RestoreFollowVisualOffset();

            if (_spectating)
            {
                StopSpectating();
            }

            ClearFollowLockFade();
            ClearClickSceneTransitionFade();
            _hudVisibility.Restore();
            DestroySpectatorUi();
            SpectatorClientAddon.Detach(this);
            SpectatorFadeOverlay.Dispose();
            SpectatorAssets.Dispose();
            HKMP.Spectator.API.SpectatorAPI.UnbindController(this);
        }

    }
}
