using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using GlobalEnums;
using Hkmp.Api.Client;
using UnityEngine;

namespace HKMP.Spectator.Client
{
    internal static class SpectatorChatInputHook
    {
        private const BindingFlags InstanceFlags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags StaticFlags =
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly Action MaintainChatInputCallback = MaintainChatInput;

        private static SpectatorController _controller;
        private static object _monoBehaviourUtil;
        private static object _chatBox;
        private static object _settings;
        private static object _openChatAction;
        private static object _openChatActionSet;
        private static object _savedOpenChatAction;
        private static object _savedOpenChatActionSet;
        private static FieldInfo _updateEventField;
        private static FieldInfo _chatBoxGroupField;
        private static FieldInfo _componentGroupParentField;
        private static FieldInfo _isOpenField;
        private static FieldInfo _messagesField;
        private static FieldInfo _chatInputField;
        private static MethodInfo _componentGroupIsActiveMethod;
        private static MethodInfo _componentGroupSetActiveMethod;
        private static MethodInfo _chatMessageToggleMethod;
        private static MethodInfo _chatInputSetActiveMethod;
        private static MethodInfo _chatInputFocusMethod;
        private static MethodInfo _hideChatInputMethod;
        private static MethodInfo _setEnabledHeroActionsMethod;
        private static MethodInfo _debugSetLockKeyBindsMethod;
        private static PropertyInfo _settingsKeybindsProperty;
        private static PropertyInfo _keybindsOpenChatProperty;
        private static PropertyInfo _actionEnabledProperty;
        private static PropertyInfo _actionSetEnabledProperty;
        private static PropertyInfo _actionIsPressedProperty;
        private static PropertyInfo _actionOwnerProperty;
        private static PropertyInfo _actionBindingsProperty;
        private static bool _savedActionEnabled;
        private static bool _savedActionSetEnabled;
        private static bool _hasSavedActionState;
        private static bool _installed;
        private static bool _loggedPreparation;
        private static bool _loggedActionPress;
        private static bool _loggedForcedOpen;
        private static float _nextInstallAttemptAt;
        private static float _nextFailureLogAt;

        public static bool IsInstalled
        {
            get { return _installed; }
        }

        public static bool IsChatInputOpen
        {
            get { return IsChatWindowOpen(); }
        }

        public static void EnsureInstalled(SpectatorController controller)
        {
            if (controller == null)
            {
                return;
            }

            _controller = controller;
            if (_installed || Time.unscaledTime < _nextInstallAttemptAt)
            {
                return;
            }

            _nextInstallAttemptAt = Time.unscaledTime + 1f;
            Install();
        }

        public static void Uninstall(SpectatorController controller)
        {
            if (!ReferenceEquals(_controller, controller))
            {
                return;
            }

            _controller = null;
            RestoreOpenChatActionState();
            RemoveUpdateCallback();
            ClearCachedReferences();
            _installed = false;
            _loggedPreparation = false;
            _loggedActionPress = false;
            _loggedForcedOpen = false;
        }

        private static void Install()
        {
            try
            {
                Assembly hkmpAssembly = typeof(IClientApi).Assembly;
                Type monoBehaviourUtilType = hkmpAssembly.GetType("Hkmp.Util.MonoBehaviourUtil", false);
                Type uiManagerType = hkmpAssembly.GetType("Hkmp.Ui.UiManager", false);
                Type chatBoxType = hkmpAssembly.GetType("Hkmp.Ui.Chat.ChatBox", false);
                Type settingsType = hkmpAssembly.GetType("Hkmp.Game.Settings.ModSettings", false);
                Type chatMessageType = hkmpAssembly.GetType("Hkmp.Ui.Chat.ChatMessage", false);
                if (monoBehaviourUtilType == null || uiManagerType == null || chatBoxType == null ||
                    settingsType == null || chatMessageType == null)
                {
                    throw new TypeLoadException("HKMP update, UI, settings, or chat types could not be resolved.");
                }

                FieldInfo instanceField = monoBehaviourUtilType.GetField("Instance", StaticFlags);
                _updateEventField = monoBehaviourUtilType.GetField("OnUpdateEvent", InstanceFlags);
                FieldInfo internalChatBoxField = uiManagerType.GetField("InternalChatBox", StaticFlags);
                if (instanceField == null || _updateEventField == null || internalChatBoxField == null)
                {
                    throw new MissingFieldException("HKMP update event or internal chat instance field could not be resolved.");
                }

                _monoBehaviourUtil = instanceField.GetValue(null);
                _chatBox = internalChatBoxField.GetValue(null);
                if (_monoBehaviourUtil == null || _chatBox == null)
                {
                    throw new InvalidOperationException("HKMP update loop or chat instance is not initialized yet.");
                }

                if (!chatBoxType.IsInstanceOfType(_chatBox))
                {
                    throw new InvalidCastException("HKMP internal chat instance has an unexpected runtime type.");
                }

                _chatBoxGroupField = chatBoxType.GetField("_chatBoxGroup", InstanceFlags);
                _isOpenField = chatBoxType.GetField("_isOpen", InstanceFlags);
                _messagesField = chatBoxType.GetField("_messages", InstanceFlags);
                _chatInputField = chatBoxType.GetField("_chatInput", InstanceFlags);
                _hideChatInputMethod = chatBoxType.GetMethod("HideChatInput", InstanceFlags, null, Type.EmptyTypes, null);
                _setEnabledHeroActionsMethod = chatBoxType.GetMethod(
                    "SetEnabledHeroActions", StaticFlags, null, new[] { typeof(bool) }, null);
                _chatMessageToggleMethod = chatMessageType.GetMethod(
                    "OnChatToggle", InstanceFlags, null, new[] { typeof(bool) }, null);

                if (_chatBoxGroupField == null || _isOpenField == null || _isOpenField.FieldType != typeof(bool) ||
                    _messagesField == null || !_messagesField.FieldType.IsArray || _chatInputField == null ||
                    _hideChatInputMethod == null || _chatMessageToggleMethod == null ||
                    _setEnabledHeroActionsMethod == null)
                {
                    throw new MissingMemberException("One or more HKMP chat opening members could not be resolved.");
                }

                object chatInput = _chatInputField.GetValue(_chatBox);
                if (chatInput == null)
                {
                    throw new InvalidOperationException("HKMP chat input component is not initialized.");
                }

                Type chatInputType = chatInput.GetType();
                _chatInputSetActiveMethod = chatInputType.GetMethod(
                    "SetActive", InstanceFlags, null, new[] { typeof(bool) }, null);
                _chatInputFocusMethod = chatInputType.GetMethod(
                    "Focus", InstanceFlags, null, Type.EmptyTypes, null);
                if (_chatInputSetActiveMethod == null || _chatInputFocusMethod == null)
                {
                    throw new MissingMethodException("HKMP chat input activation or focus method could not be resolved.");
                }

                Type componentGroupType = _chatBoxGroupField.FieldType;
                _componentGroupParentField = componentGroupType.GetField("_parent", InstanceFlags);
                _componentGroupIsActiveMethod = componentGroupType.GetMethod(
                    "IsActive", InstanceFlags, null, Type.EmptyTypes, null);
                _componentGroupSetActiveMethod = componentGroupType.GetMethod(
                    "SetActive", InstanceFlags, null, new[] { typeof(bool) }, null);
                if (_componentGroupParentField == null || _componentGroupIsActiveMethod == null ||
                    _componentGroupSetActiveMethod == null || _componentGroupIsActiveMethod.ReturnType != typeof(bool) ||
                    _componentGroupSetActiveMethod.ReturnType != typeof(void))
                {
                    throw new MissingMemberException("HKMP ComponentGroup activation members could not be resolved.");
                }

                Type debugModType = hkmpAssembly.GetType("Hkmp.Imports.DebugMod", false);
                if (debugModType != null)
                {
                    _debugSetLockKeyBindsMethod = debugModType.GetMethod(
                        "SetLockKeyBinds", StaticFlags, null, new[] { typeof(bool) }, null);
                }

                Delegate current = _updateEventField.GetValue(_monoBehaviourUtil) as Delegate;
                _settings = FindSettingsInSubscribers(current, settingsType);
                ResolveOpenChatAction(settingsType);
                Delegate withoutPreviousCallback = Delegate.Remove(current, MaintainChatInputCallback);
                Delegate ordered = Delegate.Combine(MaintainChatInputCallback, withoutPreviousCallback);
                _updateEventField.SetValue(_monoBehaviourUtil, ordered);

                _installed = true;
                Modding.Logger.Log("[HKMP.Spectator] HKMP chat pre-input callback installed before HKMP input handlers.");
                if (_openChatAction != null)
                {
                    Modding.Logger.Log("[HKMP.Spectator] HKMP OpenChat action resolved. ActionSetEnabled=" +
                        ReadBoolean(_openChatActionSet, _actionSetEnabledProperty, false) +
                        ", ActionEnabled=" + ReadBoolean(_openChatAction, _actionEnabledProperty, false) + ".");
                }
                else
                {
                    Modding.Logger.LogWarn("[HKMP.Spectator] HKMP OpenChat action has not been resolved yet; it will be retried.");
                }
            }
            catch (Exception exception)
            {
                _installed = false;
                RemoveUpdateCallback();
                if (Time.unscaledTime >= _nextFailureLogAt)
                {
                    _nextFailureLogAt = Time.unscaledTime + 10f;
                    Modding.Logger.LogError(
                        "[HKMP.Spectator] Could not install HKMP chat pre-input callback: " +
                        exception.GetType().Name + ": " + exception.Message);
                }
            }
        }

        private static void ClearCachedReferences()
        {
            _monoBehaviourUtil = null;
            _chatBox = null;
            _settings = null;
            _openChatAction = null;
            _openChatActionSet = null;
            _savedOpenChatAction = null;
            _savedOpenChatActionSet = null;
            _updateEventField = null;
            _chatBoxGroupField = null;
            _componentGroupParentField = null;
            _isOpenField = null;
            _messagesField = null;
            _chatInputField = null;
            _componentGroupIsActiveMethod = null;
            _componentGroupSetActiveMethod = null;
            _chatMessageToggleMethod = null;
            _chatInputSetActiveMethod = null;
            _chatInputFocusMethod = null;
            _hideChatInputMethod = null;
            _setEnabledHeroActionsMethod = null;
            _debugSetLockKeyBindsMethod = null;
            _settingsKeybindsProperty = null;
            _keybindsOpenChatProperty = null;
            _actionEnabledProperty = null;
            _actionSetEnabledProperty = null;
            _actionIsPressedProperty = null;
            _actionOwnerProperty = null;
            _actionBindingsProperty = null;
            _hasSavedActionState = false;
            _savedActionEnabled = false;
            _savedActionSetEnabled = false;
        }

        private static void RemoveUpdateCallback()
        {
            if (_monoBehaviourUtil == null || _updateEventField == null)
            {
                return;
            }

            try
            {
                Delegate current = _updateEventField.GetValue(_monoBehaviourUtil) as Delegate;
                Delegate remaining = Delegate.Remove(current, MaintainChatInputCallback);
                _updateEventField.SetValue(_monoBehaviourUtil, remaining);
            }
            catch (Exception exception)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Could not remove HKMP chat pre-input callback: " +
                    exception.GetType().Name + ": " + exception.Message);
            }
        }

        private static object FindSettingsInSubscribers(Delegate subscribers, Type settingsType)
        {
            if (subscribers == null || settingsType == null)
            {
                return null;
            }

            List<object> visited = new List<object>();
            foreach (Delegate subscriber in subscribers.GetInvocationList())
            {
                object found = FindSettingsInObject(subscriber.Target, settingsType, 0, visited);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        private static object FindSettingsInObject(object candidate, Type settingsType, int depth, List<object> visited)
        {
            if (candidate == null)
            {
                return null;
            }

            if (settingsType.IsInstanceOfType(candidate))
            {
                return candidate;
            }

            if (depth >= 4 || candidate is string || candidate is UnityEngine.Object || candidate is Type)
            {
                return null;
            }

            for (int i = 0; i < visited.Count; i++)
            {
                if (ReferenceEquals(visited[i], candidate))
                {
                    return null;
                }
            }
            visited.Add(candidate);

            Type candidateType = candidate.GetType();
            if (candidateType.IsPrimitive || candidateType.IsEnum || candidateType.Assembly != settingsType.Assembly)
            {
                return null;
            }

            FieldInfo[] fields = candidateType.GetFields(InstanceFlags);
            for (int i = 0; i < fields.Length; i++)
            {
                FieldInfo field = fields[i];
                if (field.IsStatic)
                {
                    continue;
                }

                object value;
                try
                {
                    value = field.GetValue(candidate);
                }
                catch
                {
                    continue;
                }

                if (settingsType.IsInstanceOfType(value))
                {
                    return value;
                }
            }

            for (int i = 0; i < fields.Length; i++)
            {
                FieldInfo field = fields[i];
                if (field.IsStatic || field.FieldType.IsPrimitive || field.FieldType.IsEnum || field.FieldType == typeof(string))
                {
                    continue;
                }

                object value;
                try
                {
                    value = field.GetValue(candidate);
                }
                catch
                {
                    continue;
                }

                if (value == null || value is UnityEngine.Object || value is Delegate || value is Type)
                {
                    continue;
                }

                object found = FindSettingsInObject(value, settingsType, depth + 1, visited);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        private static void ResolveOpenChatAction(Type settingsType = null)
        {
            if (_settings == null || _openChatAction != null)
            {
                return;
            }

            try
            {
                if (settingsType == null)
                {
                    settingsType = _settings.GetType();
                }

                _settingsKeybindsProperty = settingsType.GetProperty("Keybinds", InstanceFlags);
                if (_settingsKeybindsProperty == null)
                {
                    return;
                }

                object keybinds = _settingsKeybindsProperty.GetValue(_settings, null);
                if (keybinds == null)
                {
                    return;
                }

                _keybindsOpenChatProperty = keybinds.GetType().GetProperty("OpenChat", InstanceFlags);
                if (_keybindsOpenChatProperty == null)
                {
                    return;
                }

                _openChatAction = _keybindsOpenChatProperty.GetValue(keybinds, null);
                if (_openChatAction == null)
                {
                    return;
                }

                Type actionType = _openChatAction.GetType();
                _actionEnabledProperty = actionType.GetProperty("Enabled", InstanceFlags);
                _actionIsPressedProperty = actionType.GetProperty("IsPressed", InstanceFlags);
                _actionOwnerProperty = actionType.GetProperty("Owner", InstanceFlags);
                _actionBindingsProperty = actionType.GetProperty("UnfilteredBindings", InstanceFlags);
                if (_actionOwnerProperty != null)
                {
                    _openChatActionSet = _actionOwnerProperty.GetValue(_openChatAction, null);
                }

                if (_openChatActionSet != null)
                {
                    _actionSetEnabledProperty = _openChatActionSet.GetType().GetProperty("Enabled", InstanceFlags);
                }
            }
            catch (Exception exception)
            {
                if (Time.unscaledTime >= _nextFailureLogAt)
                {
                    _nextFailureLogAt = Time.unscaledTime + 10f;
                    Modding.Logger.LogError(
                        "[HKMP.Spectator] Could not resolve HKMP OpenChat action: " +
                        exception.GetType().Name + ": " + exception.Message);
                }
            }
        }

        private static void MaintainChatInput()
        {
            try
            {
                SpectatorController controller = _controller;
                if (controller == null || !controller.CanPrepareChatInput)
                {
                    RestoreOpenChatActionState();
                    return;
                }

                GameManager gameManager = GameManager.instance;
                if (gameManager == null || gameManager.gameState != GameState.PLAYING ||
                    gameManager.IsInSceneTransition || gameManager.IsLoadingSceneTransition)
                {
                    return;
                }

                if (_settings == null || _openChatAction == null)
                {
                    Assembly hkmpAssembly = typeof(IClientApi).Assembly;
                    Type settingsType = hkmpAssembly.GetType("Hkmp.Game.Settings.ModSettings", false);
                    _settings = FindSettingsInSubscribers(_updateEventField == null || _monoBehaviourUtil == null
                        ? null
                        : _updateEventField.GetValue(_monoBehaviourUtil) as Delegate, settingsType);
                    ResolveOpenChatAction(settingsType);
                }

                UIManager uiManager = UIManager.instance;
                if (uiManager == null)
                {
                    return;
                }

                if (uiManager.uiState != UIState.PLAYING)
                {
                    uiManager.SetState(UIState.PLAYING);
                }

                ActivateChatGroupHierarchy(_chatBox);
                EnsureOpenChatActionEnabled();

                HeroController hero = HeroController.instance;
                if (hero != null && hero.cState.nailCharging)
                {
                    hero.cState.nailCharging = false;
                }

                if (!_loggedPreparation)
                {
                    Modding.Logger.Log("[HKMP.Spectator] HKMP chat UI prepared before CheckKeyBinds.");
                    _loggedPreparation = true;
                }

                if (!IsChatWindowOpen() && IsOpenChatPressed())
                {
                    ForceOpenChatInput();
                    return;
                }
            }
            catch (Exception exception)
            {
                if (Time.unscaledTime >= _nextFailureLogAt)
                {
                    _nextFailureLogAt = Time.unscaledTime + 10f;
                    Modding.Logger.LogError(
                        "[HKMP.Spectator] Could not prepare HKMP chat UI: " +
                        exception.GetType().Name + ": " + exception.Message);
                }
            }
        }

        private static void EnsureOpenChatActionEnabled()
        {
            if (_openChatAction == null || _openChatActionSet == null ||
                _actionEnabledProperty == null || _actionSetEnabledProperty == null)
            {
                return;
            }

            if (!_hasSavedActionState || !ReferenceEquals(_savedOpenChatAction, _openChatAction) ||
                !ReferenceEquals(_savedOpenChatActionSet, _openChatActionSet))
            {
                RestoreOpenChatActionState();
                _savedOpenChatAction = _openChatAction;
                _savedOpenChatActionSet = _openChatActionSet;
                _savedActionEnabled = ReadBoolean(_openChatAction, _actionEnabledProperty, true);
                _savedActionSetEnabled = ReadBoolean(_openChatActionSet, _actionSetEnabledProperty, true);
                _hasSavedActionState = true;
            }

            WriteBoolean(_openChatActionSet, _actionSetEnabledProperty, true);
            WriteBoolean(_openChatAction, _actionEnabledProperty, true);
        }

        private static void RestoreOpenChatActionState()
        {
            if (!_hasSavedActionState)
            {
                return;
            }

            WriteBoolean(_savedOpenChatAction, _actionEnabledProperty, _savedActionEnabled);
            WriteBoolean(_savedOpenChatActionSet, _actionSetEnabledProperty, _savedActionSetEnabled);
            _savedOpenChatAction = null;
            _savedOpenChatActionSet = null;
            _hasSavedActionState = false;
            _savedActionEnabled = false;
            _savedActionSetEnabled = false;
        }

        private static bool IsOpenChatPressed()
        {
            if (_openChatAction != null && _actionIsPressedProperty != null &&
                ReadBoolean(_openChatAction, _actionIsPressedProperty, false))
            {
                if (!_loggedActionPress)
                {
                    Modding.Logger.Log("[HKMP.Spectator] HKMP OpenChat action press detected.");
                    _loggedActionPress = true;
                }
                return true;
            }

            if (_actionBindingsProperty != null && _openChatAction != null)
            {
                try
                {
                    object bindingValue = _actionBindingsProperty.GetValue(_openChatAction, null);
                    IEnumerable bindings = bindingValue as IEnumerable;
                    if (bindings != null)
                    {
                        foreach (object binding in bindings)
                        {
                            if (binding == null || binding.GetType().Name.IndexOf("KeyBindingSource", StringComparison.OrdinalIgnoreCase) < 0)
                            {
                                continue;
                            }

                            PropertyInfo nameProperty = binding.GetType().GetProperty("Name", InstanceFlags);
                            string bindingName = nameProperty == null ? null : nameProperty.GetValue(binding, null) as string;
                            KeyCode key;
                            if (TryParseKeyCode(bindingName, out key) && Input.GetKeyDown(key))
                            {
                                Modding.Logger.Log("[HKMP.Spectator] Keyboard binding " + key + " activated HKMP chat fallback.");
                                return true;
                            }
                        }
                    }
                }
                catch (Exception exception)
                {
                    if (Time.unscaledTime >= _nextFailureLogAt)
                    {
                        _nextFailureLogAt = Time.unscaledTime + 10f;
                        Modding.Logger.LogError(
                            "[HKMP.Spectator] Could not inspect HKMP chat keyboard bindings: " +
                            exception.GetType().Name + ": " + exception.Message);
                    }
                }
            }

            if (Input.GetKeyDown(KeyCode.T))
            {
                Modding.Logger.Log("[HKMP.Spectator] Default HKMP chat key T activated the spectator input fallback.");
                return true;
            }

            _loggedActionPress = false;
            return false;
        }

        private static bool TryParseKeyCode(string bindingName, out KeyCode key)
        {
            key = KeyCode.None;
            if (string.IsNullOrWhiteSpace(bindingName))
            {
                return false;
            }

            string name = bindingName.Trim();
            if (name.StartsWith("Key ", StringComparison.OrdinalIgnoreCase))
            {
                name = name.Substring(4).Trim();
            }
            if (name.StartsWith("Keyboard ", StringComparison.OrdinalIgnoreCase))
            {
                name = name.Substring(9).Trim();
            }

            if (Enum.TryParse(name, true, out key) && key != KeyCode.None)
            {
                return true;
            }

            return false;
        }

        private static void ForceOpenChatInput()
        {
            if (_chatBox == null || IsChatWindowOpen())
            {
                return;
            }

            try
            {
                ActivateChatGroupHierarchy(_chatBox);
                _isOpenField.SetValue(_chatBox, true);

                Array messages = _messagesField.GetValue(_chatBox) as Array;
                if (messages != null)
                {
                    foreach (object message in messages)
                    {
                        if (message != null)
                        {
                            _chatMessageToggleMethod.Invoke(message, new object[] { true });
                        }
                    }
                }

                object chatInput = _chatInputField.GetValue(_chatBox);
                _chatInputSetActiveMethod.Invoke(chatInput, new object[] { true });
                _chatInputFocusMethod.Invoke(chatInput, null);

                if (InputHandler.Instance != null)
                {
                    InputHandler.Instance.StopMouseInput();
                    InputHandler.Instance.PreventPause();
                }

                _setEnabledHeroActionsMethod.Invoke(null, new object[] { false });
                if (_debugSetLockKeyBindsMethod != null)
                {
                    _debugSetLockKeyBindsMethod.Invoke(null, new object[] { true });
                }

                if (!_loggedForcedOpen)
                {
                    Modding.Logger.Log("[HKMP.Spectator] HKMP chat input opened through the spectator input fallback.");
                    _loggedForcedOpen = true;
                }
            }
            catch (Exception exception)
            {
                try
                {
                    _hideChatInputMethod.Invoke(_chatBox, null);
                }
                catch
                {
                }

                Modding.Logger.LogError(
                    "[HKMP.Spectator] Could not force-open HKMP chat input: " +
                    exception.GetType().Name + ": " + exception.Message);
            }
        }

        private static bool IsChatWindowOpen()
        {
            return _chatBox != null && _isOpenField != null && ReadBoolean(_chatBox, _isOpenField, false);
        }

        private static void ActivateChatGroupHierarchy(object chatBox)
        {
            if (chatBox == null || _chatBoxGroupField == null || _componentGroupParentField == null ||
                _componentGroupIsActiveMethod == null || _componentGroupSetActiveMethod == null)
            {
                return;
            }

            object group = _chatBoxGroupField.GetValue(chatBox);
            if (group == null)
            {
                return;
            }

            List<object> hierarchy = new List<object>();
            object current = group;
            for (int depth = 0; current != null && depth < 32; depth++)
            {
                hierarchy.Add(current);
                current = _componentGroupParentField.GetValue(current);
            }

            for (int i = hierarchy.Count - 1; i >= 0; i--)
            {
                object item = hierarchy[i];
                object activeValue = _componentGroupIsActiveMethod.Invoke(item, null);
                if (activeValue is bool && !(bool)activeValue)
                {
                    _componentGroupSetActiveMethod.Invoke(item, new object[] { true });
                }
            }
        }

        private static bool ReadBoolean(object target, PropertyInfo property, bool defaultValue)
        {
            if (target == null || property == null || property.PropertyType != typeof(bool))
            {
                return defaultValue;
            }

            try
            {
                object value = property.GetValue(target, null);
                return value is bool ? (bool)value : defaultValue;
            }
            catch
            {
                return defaultValue;
            }
        }

        private static bool ReadBoolean(object target, FieldInfo field, bool defaultValue)
        {
            if (target == null || field == null || field.FieldType != typeof(bool))
            {
                return defaultValue;
            }

            try
            {
                object value = field.GetValue(target);
                return value is bool ? (bool)value : defaultValue;
            }
            catch
            {
                return defaultValue;
            }
        }

        private static void WriteBoolean(object target, PropertyInfo property, bool value)
        {
            if (target == null || property == null || property.PropertyType != typeof(bool))
            {
                return;
            }

            try
            {
                MethodInfo setter = property.GetSetMethod(true);
                if (setter != null && !setter.IsStatic)
                {
                    property.SetValue(target, value, null);
                }
            }
            catch (Exception exception)
            {
                Modding.Logger.LogError(
                    "[HKMP.Spectator] Could not update HKMP chat action state: " +
                    exception.GetType().Name + ": " + exception.Message);
            }
        }
    }
}
