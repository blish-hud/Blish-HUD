using System;
using System.Threading;
using System.Windows.Forms;
using Blish_HUD.Controls;
using Blish_HUD.Input.WinApi;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using ButtonState = Microsoft.Xna.Framework.Input.ButtonState;
using Control = Blish_HUD.Controls.Control;

namespace Blish_HUD.Input {

    public class MouseHandler : IInputHandler {

        private static readonly Logger Logger = Logger.GetLogger<MouseHandler>();

        /// <summary>
        /// The current position of the mouse relative to the application.
        /// </summary>
        public Point Position => this.State.Position;

        // Point is a struct of two ints, so it cannot be marked volatile and struct
        // reads/writes are not guaranteed to be atomic. Split into two ints so each
        // coordinate can be read/written atomically via Volatile (the X/Y pair itself
        // is not a coherent snapshot, which is acceptable for this diagnostic value).
        private int _positionRawX;
        private int _positionRawY;

        public Point PositionRaw {
            get => new Point(Volatile.Read(ref _positionRawX), Volatile.Read(ref _positionRawY));
            private set {
                Volatile.Write(ref _positionRawX, value.X);
                Volatile.Write(ref _positionRawY, value.Y);
            }
        }

        /// <summary>
        /// The current state of the mouse.
        /// </summary>
        public MouseState State { get; private set; }

        private volatile bool _cameraDragging;
        /// <summary>
        /// Indicates if the camera is being dragged.
        /// </summary>
        public bool CameraDragging {
            get => _cameraDragging;
            private set => _cameraDragging = value;
        }

        private volatile Control _activeControl;
        /// <summary>
        /// The <see cref="Controls.Control" /> that the mouse last moved over.
        /// </summary>
        public Control ActiveControl {
            get => _activeControl;
            private set {
                _activeControl = value;
                _hudFocused    = value != null;

                Control.ActiveControl = value;
            }
        }

        private volatile bool _cursorIsVisible = true;

        private bool _recentlyEnabled = false;

        /// <summary>
        /// Indicates if the hardware mouse is currently visible.  When <c>false</c>,
        /// this typically indicates that the user is rotating their camera or in action
        /// camera mode.
        /// </summary>
        public bool CursorIsVisible {
            get => _cursorIsVisible;
            set {
                if (_cursorIsVisible == value) return;

                if (!value) {
                    this.ActiveControl = null;
                }

                _cursorIsVisible = value;
            }
        }

        private volatile bool _hudFocused;
        private volatile bool _captureMouseInput;
        private MouseEventArgs _mouseEvent;

        // Tracked from hook events because Mouse.GetState() can report stale button
        // states while the hook is blocking mouse messages from reaching our window.
        private volatile bool _leftButtonDown;
        private volatile bool _middleButtonDown;
        private volatile bool _rightButtonDown;
        private volatile bool _xButton1Down;
        private volatile bool _xButton2Down;

        private readonly StagedKeyBindings _stagedKeyBindings = new StagedKeyBindings();

        internal MouseHandler() { }

        public bool HandleInput(MouseEventArgs mouseEventArgs) {
            if (mouseEventArgs.EventType == MouseEventType.MouseMoved) {
                this.PositionRaw = new Point(mouseEventArgs.PointX, mouseEventArgs.PointY);
                return false;
            }

            switch (mouseEventArgs.EventType) {
                case MouseEventType.LeftMouseButtonPressed:
                    _leftButtonDown = true;
                    break;
                case MouseEventType.LeftMouseButtonReleased:
                    _leftButtonDown = false;
                    break;
                case MouseEventType.MiddleMouseButtonPressed:
                    _middleButtonDown = true;
                    break;
                case MouseEventType.MiddleMouseButtonReleased:
                    _middleButtonDown = false;
                    break;
                case MouseEventType.RightMouseButtonPressed:
                    _rightButtonDown = true;
                    break;
                case MouseEventType.RightMouseButtonReleased:
                    _rightButtonDown = false;
                    break;
                case MouseEventType.XButton1Pressed:
                    _xButton1Down = true;
                    break;
                case MouseEventType.XButton1Released:
                    _xButton1Down = false;
                    break;
                case MouseEventType.XButton2Pressed:
                    _xButton2Down = true;
                    break;
                case MouseEventType.XButton2Released:
                    _xButton2Down = false;
                    break;
            }

            if (mouseEventArgs.EventType == MouseEventType.RightMouseButtonReleased) {
                this.CameraDragging = false;
            }

            if (_captureMouseInput) {
                _mouseEvent = mouseEventArgs;
                return true;
            }

            var activeForm = Form.ActiveForm;

            if (activeForm != null && activeForm.ClientRectangle.Contains(new System.Drawing.Point(mouseEventArgs.PointX, mouseEventArgs.PointY))) {
                // If another form is active (like Debug, Pathing editor, etc.) don't intercept
                return false;
            }

            bool hudFocused    = _hudFocused;
            var  activeControl = _activeControl;

            bool isButtonRelease = mouseEventArgs.EventType == MouseEventType.LeftMouseButtonReleased
                                || mouseEventArgs.EventType == MouseEventType.MiddleMouseButtonReleased
                                || mouseEventArgs.EventType == MouseEventType.RightMouseButtonReleased
                                || mouseEventArgs.EventType == MouseEventType.XButton1Released
                                || mouseEventArgs.EventType == MouseEventType.XButton2Released;

            bool isStaged = mouseEventArgs.MouseButton != MouseButton.None
                         && _stagedKeyBindings.ContainsMouseButton(mouseEventArgs.MouseButton);

            if (!hudFocused && mouseEventArgs.EventType == MouseEventType.RightMouseButtonPressed) {
                this.CameraDragging = true;
            }

            if ((this.CameraDragging || !_cursorIsVisible) && !isStaged) return false;

            _mouseEvent = mouseEventArgs;

            return isStaged
                || (!isButtonRelease                                                                  // Never block the users input if they are releasing a mouse button
                    && (hudFocused && activeControl != null && !activeControl.Captures.HasFlag(CaptureType.DoNotBlock))); // If no control, or if the current control has capture forced off, then do not block
        }

        internal void StageKeyBinding(KeyBinding keyBinding) {
            _stagedKeyBindings.Stage(keyBinding);
        }

        internal void UnstageKeyBinding(KeyBinding keyBinding) {
            _stagedKeyBindings.Unstage(keyBinding);
        }

        private bool HandleHookedMouseEvent(MouseEventArgs e) {
            switch (e.EventType) {
                case MouseEventType.LeftMouseButtonPressed:
                    this.LeftMouseButtonPressed?.Invoke(this, e);
                    this.MouseButtonPressed?.Invoke(this, e);
                    break;
                case MouseEventType.LeftMouseButtonReleased:
                    this.LeftMouseButtonReleased?.Invoke(this, e);
                    this.MouseButtonReleased?.Invoke(this, e);
                    break;
                case MouseEventType.MiddleMouseButtonPressed:
                    this.MiddleMouseButtonPressed?.Invoke(this, e);
                    this.MouseButtonPressed?.Invoke(this, e);
                    break;
                case MouseEventType.MiddleMouseButtonReleased:
                    this.MiddleMouseButtonReleased?.Invoke(this, e);
                    this.MouseButtonReleased?.Invoke(this, e);
                    break;
                case MouseEventType.RightMouseButtonPressed:
                    this.RightMouseButtonPressed?.Invoke(this, e);
                    this.MouseButtonPressed?.Invoke(this, e);
                    break;
                case MouseEventType.RightMouseButtonReleased:
                    this.RightMouseButtonReleased?.Invoke(this, e);
                    this.MouseButtonReleased?.Invoke(this, e);
                    break;
                case MouseEventType.XButton1Pressed:
                    this.XButton1Pressed?.Invoke(this, e);
                    this.MouseButtonPressed?.Invoke(this, e);
                    break;
                case MouseEventType.XButton1Released:
                    this.XButton1Released?.Invoke(this, e);
                    this.MouseButtonReleased?.Invoke(this, e);
                    break;
                case MouseEventType.XButton2Pressed:
                    this.XButton2Pressed?.Invoke(this, e);
                    this.MouseButtonPressed?.Invoke(this, e);
                    break;
                case MouseEventType.XButton2Released:
                    this.XButton2Released?.Invoke(this, e);
                    this.MouseButtonReleased?.Invoke(this, e);
                    break;
                case MouseEventType.MouseWheelScrolled:
                    this.MouseWheelScrolled?.Invoke(this, e);
                    break;
                default:
                    Logger.Debug("Got unsupported input {mouseDataMessage}.", e.EventType);
                    return false;
            }

            return true;
        }

        public void Update() {
            // We check if not hidden because we should act normally if cursor is just surpressed (e.g. from touch or pen input)
            this.CursorIsVisible = CursorExtern.GetCursorInfo().Flags != CursorFlags.CursorHiding;

            if (!GameService.GameIntegration.Gw2Instance.Gw2IsRunning || !GameService.GameIntegration.Gw2Instance.Gw2HasFocus || GameService.Overlay.InterfaceHidden) {
                _hudFocused = false;
                this.CameraDragging = false;
                Interlocked.Exchange(ref _mouseEvent, null);
                ReleasePressedButtons();
                return;
            }

            var prevMouseState = this.State;

            var rawMouseState = Mouse.GetState();
            var pendingEvent  = Volatile.Read(ref _mouseEvent);

            if (CameraDragging) {
                if (rawMouseState.RightButton == ButtonState.Released) {
                    Logger.Debug("Clearing stale CameraDragging state because the right mouse button is no longer pressed.");
                    this.CameraDragging = false;
                } else {
                    return;
                }
            }

            this.State = new MouseState((int) (rawMouseState.X / GameService.Graphics.UIScaleMultiplier),
                                        (int) (rawMouseState.Y / GameService.Graphics.UIScaleMultiplier),
                                        pendingEvent?.WheelDelta ?? 0, 
                                        rawMouseState.LeftButton,
                                        rawMouseState.MiddleButton,
                                        rawMouseState.RightButton,
                                        rawMouseState.XButton1,
                                        rawMouseState.XButton2);

            // Handle mouse moved
            if (prevMouseState.Position != this.State.Position) {
                if (this.CursorIsVisible) {
                    this.ActiveControl = GameService.Graphics.SpriteScreen.TriggerMouseInput(MouseEventType.MouseMoved, this.State);
                }

                this.MouseMoved?.Invoke(this, new MouseEventArgs(MouseEventType.MouseMoved));
            }

            // Handle mouse events blocked by the mouse hook
            var mouseEvent = Interlocked.Exchange(ref _mouseEvent, null);
            if (mouseEvent != null) {
                if(_recentlyEnabled) {
                    _recentlyEnabled = false;
                    SimulateNonCapturePressedEvent(mouseEvent);
                }

                HandleMouseEvent(mouseEvent);
            }
        }

        /// <summary>
        /// Forces a re-evaluation of the current mouse state against the UI.
        /// Useful when UI elements move (like scrolling) without the mouse moving.
        /// </summary>
        public void RecalculateActiveControl() {
            if (this.CursorIsVisible) {
                this.ActiveControl = GameService.Graphics.SpriteScreen.TriggerMouseInput(MouseEventType.MouseMoved, this.State);
            }
        }

        /// <summary>
        /// Meant to simulate missing parts of mouse events (button pressed events) in case the mouse hook just got enabled. This was not an "issue" prior to a fix for issue #768 as e.g. the base control just always operated with the release event.
        /// Now that the event handling there requires a primed state setup by the respective pressed event this logic exists to simulate said event. This saves us from having to pass down a special case flag to the handlers and aims to keep behaviour consistent since
        /// there will always be a press and release event and not sometimes just half of it. 
        /// </summary>
        /// <param name="mouseEvent">Current mouse event that we need to simulate the missing part for given its one of the button release cases we handle</param>
        private void SimulateNonCapturePressedEvent(MouseEventArgs mouseEvent) {
            if (!MouseInputDecoder.TryGetPressedEventType(mouseEvent.EventType, out MouseEventType pressedEventType)) {
                return;
            }

            // need to modify the State but it's basically just a copy with changed mouse button pressed states
            var tmpState = this.State;
            var left     = tmpState.LeftButton;
            var middle   = tmpState.MiddleButton;
            var right    = tmpState.RightButton;
            var xButton1 = tmpState.XButton1;
            var xButton2 = tmpState.XButton2;

            switch (mouseEvent.EventType) {
                case MouseEventType.LeftMouseButtonReleased:
                    left = ButtonState.Pressed;
                    break;
                case MouseEventType.MiddleMouseButtonReleased:
                    middle = ButtonState.Pressed;
                    break;
                case MouseEventType.RightMouseButtonReleased:
                    right = ButtonState.Pressed;
                    break;
                case MouseEventType.XButton1Released:
                    xButton1 = ButtonState.Pressed;
                    break;
                case MouseEventType.XButton2Released:
                    xButton2 = ButtonState.Pressed;
                    break;
            }

            this.State = new MouseState(tmpState.X, tmpState.Y, tmpState.ScrollWheelValue, left, middle, right, xButton1, xButton2);

            // currently unsure if the MouseData and Flags contained any additional information about the button state maybe requires some bitmagic .. (both seem to always be 0 right now?)
            HandleMouseEvent(new MouseEventArgs(pressedEventType, mouseEvent.PointX, mouseEvent.PointY, mouseEvent.MouseData, mouseEvent.Flags, mouseEvent.Time, mouseEvent.Extra));

            this.State = tmpState;
        }

        private void HandleMouseEvent(MouseEventArgs mouseEvent) {
            if (HandleHookedMouseEvent(mouseEvent) && this.CursorIsVisible) {
                GameService.Graphics.SpriteScreen.TriggerMouseInput(mouseEvent.EventType, this.State);
            }
        }

        public void OnEnable() {
            _recentlyEnabled = true;
        }

        public void OnDisable() {
            // Ensure mouse state does not remain stuck if the hook is disabled
            // (e.g. GW2 loses focus) while a mouse button is held.
            _recentlyEnabled = false;
            Interlocked.Exchange(ref _mouseEvent, null);
            _hudFocused = false;
            this.CameraDragging = false;
            ReleasePressedButtons();
        }

        /// <summary>
        /// Clears pressed button state and raises release events for buttons that were
        /// still considered pressed. This allows controls with their own drag/selection
        /// state (e.g. windows, scrollbars, text inputs) to clean up after a missed
        /// button release while the input hook was disabled.
        /// </summary>
        private void ReleasePressedButtons() {
            var state = this.State;

            bool leftPressed     = _leftButtonDown    || state.LeftButton   == ButtonState.Pressed;
            bool middlePressed   = _middleButtonDown  || state.MiddleButton == ButtonState.Pressed;
            bool rightPressed    = _rightButtonDown   || state.RightButton  == ButtonState.Pressed;
            bool xButton1Pressed = _xButton1Down      || state.XButton1     == ButtonState.Pressed;
            bool xButton2Pressed = _xButton2Down      || state.XButton2     == ButtonState.Pressed;

            _leftButtonDown    = false;
            _middleButtonDown  = false;
            _rightButtonDown   = false;
            _xButton1Down      = false;
            _xButton2Down      = false;

            bool anyPressed = leftPressed
                           || middlePressed
                           || rightPressed
                           || xButton1Pressed
                           || xButton2Pressed;

            if (!anyPressed) return;

            this.State = new MouseState(state.X,
                                        state.Y,
                                        state.ScrollWheelValue,
                                        ButtonState.Released,
                                        ButtonState.Released,
                                        ButtonState.Released,
                                        ButtonState.Released,
                                        ButtonState.Released);

            if (leftPressed) {
                var e = new MouseEventArgs(MouseEventType.LeftMouseButtonReleased);
                this.LeftMouseButtonReleased?.Invoke(this, e);
                this.MouseButtonReleased?.Invoke(this, e);
            }

            if (middlePressed) {
                var e = new MouseEventArgs(MouseEventType.MiddleMouseButtonReleased);
                this.MiddleMouseButtonReleased?.Invoke(this, e);
                this.MouseButtonReleased?.Invoke(this, e);
            }

            if (rightPressed) {
                var e = new MouseEventArgs(MouseEventType.RightMouseButtonReleased);
                this.RightMouseButtonReleased?.Invoke(this, e);
                this.MouseButtonReleased?.Invoke(this, e);
            }

            if (xButton1Pressed) {
                var e = new MouseEventArgs(MouseEventType.XButton1Released);
                this.XButton1Released?.Invoke(this, e);
                this.MouseButtonReleased?.Invoke(this, e);
            }

            if (xButton2Pressed) {
                var e = new MouseEventArgs(MouseEventType.XButton2Released);
                this.XButton2Released?.Invoke(this, e);
                this.MouseButtonReleased?.Invoke(this, e);
            }
        }

        public void UnsetActiveControl() {
            this.ActiveControl = null;
        }

        /// <summary>
        /// Enables or disables capturing mouse button input. While capturing, mouse
        /// button events are blocked from reaching the game but are still delivered
        /// to Blish HUD controls (for example, during keybinding assignment).
        /// </summary>
        public void SetMouseInputCapture(bool capture) {
            _captureMouseInput = capture;
        }

        #region Events

        public event EventHandler<MouseEventArgs> MouseMoved;
        public event EventHandler<MouseEventArgs> LeftMouseButtonPressed;
        public event EventHandler<MouseEventArgs> LeftMouseButtonReleased;
        public event EventHandler<MouseEventArgs> MiddleMouseButtonPressed;
        public event EventHandler<MouseEventArgs> MiddleMouseButtonReleased;
        public event EventHandler<MouseEventArgs> RightMouseButtonPressed;
        public event EventHandler<MouseEventArgs> RightMouseButtonReleased;
        public event EventHandler<MouseEventArgs> XButton1Pressed;
        public event EventHandler<MouseEventArgs> XButton1Released;
        public event EventHandler<MouseEventArgs> XButton2Pressed;
        public event EventHandler<MouseEventArgs> XButton2Released;
        public event EventHandler<MouseEventArgs> MouseButtonPressed;
        public event EventHandler<MouseEventArgs> MouseButtonReleased;
        public event EventHandler<MouseEventArgs> MouseWheelScrolled;

        #endregion

    }

}