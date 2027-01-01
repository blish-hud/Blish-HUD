using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Microsoft.Xna.Framework.Input;
using MouseButtonType = Blish_HUD.Input.MouseButton;

namespace Blish_HUD.Input {

    /// <summary>
    /// Allows for actions to be ran as the result of a provided key or mouse button combination.
    /// </summary>
    public class KeyBinding {

        private static readonly HashSet<Keys> _acceptedPrimaryModifierKeys = new HashSet<Keys>() { Keys.LeftAlt, Keys.RightAlt, Keys.LeftControl, Keys.RightControl, Keys.LeftShift, Keys.RightShift };

        /// <summary>
        /// Fires when the keys of the <see cref="KeyBinding"/> are changed.
        /// </summary>
        public event EventHandler<EventArgs> BindingChanged; 

        /// <summary>
        /// Fires when the <see cref="KeyBinding"/> is triggered.
        /// </summary>
        public event EventHandler<EventArgs> Activated;

        protected void OnActivated(EventArgs e) {
            Activated?.Invoke(this, e);
        }

        private Keys _primaryKey;
        /// <summary>
        /// The primary key in the binding.
        /// </summary>
        [JsonProperty]
        public Keys PrimaryKey { 
            get => _primaryKey;
            set {
                if (_primaryKey == value) {
                    return;
                }
                _primaryKey = value;
                if (value != Keys.None && _mouseButton != MouseButtonType.None) {
                    _mouseButton = MouseButtonType.None;
                }
                UpdateMouseEventSubscription();
                UpdateStaging();
                BindingChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        private MouseButtonType _mouseButton;
        /// <summary>
        /// The primary mouse button in the binding, or <see cref="MouseButton.None"/> when the binding uses a keyboard key.
        /// </summary>
        [JsonProperty]
        public MouseButtonType MouseButton {
            get => _mouseButton;
            set {
                if (_mouseButton == value) {
                    return;
                }
                _mouseButton = value;
                if (value != MouseButtonType.None && _primaryKey != Keys.None) {
                    _primaryKey = Keys.None;
                }
                UpdateMouseEventSubscription();
                UpdateStaging();
                BindingChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        private ModifierKeys _modifierKeys;
        /// <summary>
        /// Any combination of <see cref="ModifierKeys"/> required to be pressed
        /// in addition to the <see cref="PrimaryKey"/> or <see cref="MouseButton"/> for the <see cref="KeyBinding"/> to fire.
        /// </summary>
        [JsonProperty]
        public ModifierKeys ModifierKeys {
            get => _modifierKeys;
            set {
                if (_modifierKeys == value) {
                    return;
                }
                _modifierKeys = value;
                UpdateStaging();
                BindingChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        private bool _enabled;

        /// <summary>
        /// If <c>true</c>, the <see cref="KeyBinding"/> will be enabled and can be triggered by
        /// the specified key or mouse button combinations.
        /// </summary>
        [JsonProperty]
        public bool Enabled {
            get => _enabled;
            set {
                if (_enabled != value) {
                    _enabled = value;

                    if (value) {
                        GameService.Input.Keyboard.KeyStateChanged += KeyboardOnKeyStateChanged;
                        UpdateMouseEventSubscription();
                        KeyboardOnKeyStateChanged(null, null);
                    } else {
                        GameService.Input.Keyboard.KeyStateChanged -= KeyboardOnKeyStateChanged;
                        UpdateMouseEventSubscription();
                        GameService.Input.Keyboard.UnstageKeyBinding(this);
                        GameService.Input.Mouse.UnstageKeyBinding(this);
                    }

                    Reset();
                }
            }
        }

        private bool _blockSequenceFromGw2 = false;

        /// <summary>
        /// If <c>true</c>, the <see cref="PrimaryKey"/> or <see cref="MouseButton"/> is not sent to the game when it is
        /// the final input pressed in the keybinding sequence.
        /// </summary>
        [JsonIgnore]
        public bool BlockSequenceFromGw2 {
            get => _blockSequenceFromGw2;
            set {
                if (_blockSequenceFromGw2 == value) {
                    return;
                }

                _blockSequenceFromGw2 = value;

                UpdateStaging();
            }
        }

        /// <summary>
        /// Indicates if the <see cref="KeyBinding"/> is actively triggered.
        /// If triggered with <see cref="ManuallyTrigger"/>(), this
        /// will report <c>true</c> for only a single frame.
        /// </summary>
        [JsonIgnore]
        public bool IsTriggering { get; private set; }

        /// <summary>
        /// If <c>true</c>, then the <see cref="KeyBinding"/> will not trigger when the user is in an in-game or Blish HUD text field.
        /// </summary>
        public bool IgnoreWhenInTextField { get; set; } = true;

        private bool _mouseEventsSubscribed;

        public KeyBinding() { /* NOOP */ }

        public KeyBinding(Keys primaryKey) : this(ModifierKeys.None, primaryKey) { /* NOOP */ }

        public KeyBinding(ModifierKeys modifierKeys, Keys primaryKey) {
            _modifierKeys = modifierKeys;
            _primaryKey   = primaryKey;
        }

        public KeyBinding(MouseButtonType mouseButton) : this(ModifierKeys.None, mouseButton) { /* NOOP */ }

        public KeyBinding(ModifierKeys modifierKeys, MouseButtonType mouseButton) {
            _modifierKeys = modifierKeys;
            _mouseButton  = mouseButton;
            _primaryKey   = Keys.None;
        }

        /// <summary>
        /// Atomically updates the modifier keys, primary key, and mouse button of the binding.
        /// </summary>
        public void SetBinding(ModifierKeys modifierKeys, Keys primaryKey, MouseButtonType mouseButton) {
            if (mouseButton != MouseButtonType.None) {
                primaryKey = Keys.None;
            } else if (primaryKey != Keys.None) {
                mouseButton = MouseButtonType.None;
            }

            if (_modifierKeys == modifierKeys && _primaryKey == primaryKey && _mouseButton == mouseButton) {
                return;
            }

            _modifierKeys = modifierKeys;
            _primaryKey   = primaryKey;
            _mouseButton  = mouseButton;

            UpdateMouseEventSubscription();
            UpdateStaging();
            BindingChanged?.Invoke(this, EventArgs.Empty);
        }

        private void UpdateMouseEventSubscription() {
            bool shouldSubscribe = _enabled && _mouseButton != MouseButtonType.None;
            if (shouldSubscribe == _mouseEventsSubscribed) return;

            if (shouldSubscribe) {
                GameService.Input.Mouse.MouseButtonPressed  += MouseOnMouseButtonPressed;
                GameService.Input.Mouse.MouseButtonReleased += MouseOnMouseButtonReleased;
            } else {
                GameService.Input.Mouse.MouseButtonPressed  -= MouseOnMouseButtonPressed;
                GameService.Input.Mouse.MouseButtonReleased -= MouseOnMouseButtonReleased;
            }

            _mouseEventsSubscribed = shouldSubscribe;
        }

        private void KeyboardOnKeyStateChanged(object sender, KeyboardEventArgs e) {
            if (!_enabled) return;

            if (_mouseButton != MouseButtonType.None) {
                if (this.IgnoreWhenInTextField && GameService.Input.Keyboard.TextFieldIsActive()) return;
                UpdateStaging();
                return;
            }

            if (this.PrimaryKey == Keys.None 
             || (this.IgnoreWhenInTextField && GameService.Input.Keyboard.TextFieldIsActive())) return;

            CheckTrigger(GameService.Input.Keyboard.ActiveModifiers, GameService.Input.Keyboard.KeysDown);
        }

        private void MouseOnMouseButtonPressed(object sender, MouseEventArgs e) {
            if (!_enabled || _mouseButton == MouseButtonType.None || e.MouseButton != _mouseButton) return;
            if (this.IgnoreWhenInTextField && GameService.Input.Keyboard.TextFieldIsActive()) return;

            if (!ModifiersMatch(GameService.Input.Keyboard.ActiveModifiers)) {
                UpdateStaging();
                StopFiring();
                return;
            }

            if (this.BlockSequenceFromGw2) {
                GameService.Input.Mouse.StageKeyBinding(this);
            }

            Fire();
        }

        private void MouseOnMouseButtonReleased(object sender, MouseEventArgs e) {
            if (!_enabled || _mouseButton == MouseButtonType.None || e.MouseButton != _mouseButton) return;

            StopFiring();
        }

        private void Reset() {
            StopFiring();
        }

        private void Fire() {
            if (this.IsTriggering) return;

            this.IsTriggering = true;

            ManuallyTrigger();
        }

        private void StopFiring() {
            this.IsTriggering = false;
        }

        private bool ModifiersMatch(ModifierKeys activeModifiers) {
            return activeModifiers == this.ModifierKeys
                || (_mouseButton == MouseButtonType.None && _acceptedPrimaryModifierKeys.Contains(_primaryKey));
        }

        private void UpdateStaging() {
            // Disabling the binding already unstages it
            if (!_enabled) return;

            bool useMouse      = _mouseButton != MouseButtonType.None;
            bool hasBinding    = useMouse || _primaryKey != Keys.None;
            bool shouldStage   = hasBinding && _blockSequenceFromGw2 && ModifiersMatch(GameService.Input.Keyboard.ActiveModifiers);

            if (useMouse) {
                GameService.Input.Keyboard.UnstageKeyBinding(this);

                if (shouldStage) {
                    GameService.Input.Mouse.StageKeyBinding(this);
                } else {
                    GameService.Input.Mouse.UnstageKeyBinding(this);
                }
            } else {
                GameService.Input.Mouse.UnstageKeyBinding(this);

                if (shouldStage) {
                    GameService.Input.Keyboard.StageKeyBinding(this);
                } else {
                    GameService.Input.Keyboard.UnstageKeyBinding(this);
                }
            }
        }

        private void CheckTrigger(ModifierKeys activeModifiers, IEnumerable<Keys> pressedKeys) {
            if (ModifiersMatch(activeModifiers)) {
                if (this.BlockSequenceFromGw2) {
                    GameService.Input.Keyboard.StageKeyBinding(this);
                }

                if (pressedKeys.Contains(this.PrimaryKey)) {
                    Fire();
                    return;
                }
            } else {
                GameService.Input.Keyboard.UnstageKeyBinding(this);
            }

            StopFiring();
        }

        /// <summary>
        /// Gets a display string representing the <see cref="KeyBinding"/> suitable
        /// for display in the UI.
        /// </summary>
        public string GetBindingDisplayText() {
            return _mouseButton != MouseButtonType.None
                       ? KeysUtil.GetFriendlyName(this.ModifierKeys, this.MouseButton)
                       : KeysUtil.GetFriendlyName(this.ModifierKeys, this.PrimaryKey);
        }

        /// <summary>
        /// Manually triggers the actions bound to this <see cref="KeyBinding"/>.
        /// </summary>
        public void ManuallyTrigger() {
            OnActivated(EventArgs.Empty);
        }

    }

}
