using System;
using System.Collections.Generic;
using System.Reflection;
using System.Linq.Expressions;
using UnityEngine;

namespace HKMP.Spectator.Client
{
    internal static partial class SpectatorChatInputHook
    {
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

        private static Func<bool> CreateChatReader(object box, FieldInfo field)
        {
            if (field?.FieldType != typeof(bool)) return null;
            try
            {
                var value = Expression.Field(Expression.Constant(box), field);
                return Expression.Lambda<Func<bool>>(value).Compile();
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static bool IsChatWindowOpen()
        {
            if (_readChatOpen != null) return _readChatOpen();
            return _chatBox != null && _isOpenField != null && ReadBoolean(_chatBox, _isOpenField, false);
        }

        private static readonly List<object> ChatHierarchy = new(8);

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

            var hierarchy = ChatHierarchy;
            hierarchy.Clear();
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
            hierarchy.Clear();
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
                if (target is InControl.PlayerAction action && property.Name == "Enabled")
                {
                    if (action.Enabled != value) action.Enabled = value;
                    return;
                }
                if (target is InControl.PlayerActionSet set && property.Name == "Enabled")
                {
                    if (set.Enabled != value) set.Enabled = value;
                    return;
                }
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
