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
        private MouseEventArgs _mouseEvent;

        // Tracked from hook events because Mouse.GetState() can report stale button
        // states while the hook is blocking mouse messages from reaching our window.
        private volatile bool _leftButtonDown;
        private volatile bool _rightButtonDown;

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
                case MouseEventType.RightMouseButtonPressed:
                    _rightButtonDown = true;
                    break;
                case MouseEventType.RightMouseButtonReleased:
                    _rightButtonDown = false;
                    break;
            }

            if (mouseEventArgs.EventType == MouseEventType.RightMouseButtonReleased) {
                this.CameraDragging = false;
            }

            var activeForm = Form.ActiveForm;

            if (activeForm != null && activeForm.ClientRectangle.Contains(new System.Drawing.Point(mouseEventArgs.PointX, mouseEventArgs.PointY))) {
                // If another form is active (like Debug, Pathing editor, etc.) don't intercept
                return false;
            }

            bool hudFocused    = _hudFocused;
            var  activeControl = _activeControl;

            if (!hudFocused && mouseEventArgs.EventType == MouseEventType.RightMouseButtonPressed) {
                this.CameraDragging = true;
            }

            if (this.CameraDragging || !_cursorIsVisible) return false;

            _mouseEvent = mouseEventArgs;

            return mouseEventArgs.EventType != MouseEventType.LeftMouseButtonReleased             // Never block the users input if they are releasing the left mouse button
                && mouseEventArgs.EventType != MouseEventType.RightMouseButtonReleased            // Never block the users input if they are releasing the right mouse button
                && (hudFocused && activeControl != null && !activeControl.Captures.HasFlag(CaptureType.DoNotBlock)); // If no control, or if the current control has capture forced off, then do not block
        }

        private bool HandleHookedMouseEvent(MouseEventArgs e) {
            switch (e.EventType) {
                case MouseEventType.LeftMouseButtonPressed:
                    this.LeftMouseButtonPressed?.Invoke(this, e);
                    break;
                case MouseEventType.LeftMouseButtonReleased:
                    this.LeftMouseButtonReleased?.Invoke(this, e);
                    break;
                case MouseEventType.RightMouseButtonPressed:
                    this.RightMouseButtonPressed?.Invoke(this, e);
                    break;
                case MouseEventType.RightMouseButtonReleased:
                    this.RightMouseButtonReleased?.Invoke(this, e);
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
        /// Meant to simulate missing parts of mouse events (LeftMouseButtonPressed and RightMouseButtonPressed) in case the mouse hook just got enabled. This was not an "issue" prior to a fix for issue #768 as e.g. the base control just always operated with the release event.
        /// Now that the event handling there requires a primed state setup by the respective pressed event this logic exists to simulate said event. This saves us from having to pass down a special case flag to the handlers and aims to keep behaviour consistent since
        /// there will always be a press and release event and not sometimes just half of it. 
        /// </summary>
        /// <param name="mouseEvent">Current mouse event that we need to simulate the missing part for given its one of the 2 cases we even want to handle</param>
        private void SimulateNonCapturePressedEvent(MouseEventArgs mouseEvent) {
            // What state keeping do we need to even mess with? (Considering public fields of this class accessed by other methods in the handler chain)
            // no need to worry about PositionRaw as it will be the same as the simulated event
            // no need to worry about CameraDragging as it will be the same as the simulated event
            // ActiveControl is not changed by the mouse event so we also dont have to worry about that one either (targets of the events may choose to alter this as necessary but that is normal behaviour then)

            // need to modify the State but it's basically just a copy with changed mouse button pressed states

            // we don't necessarily have to check the previous mouse state here as an additional security as this can only be happening on the enable / disable chain right now
            // -> the previous state may also be a dangling leftover so it should even be safer to ignore it

            var tmpState = this.State;
            if (mouseEvent.EventType == MouseEventType.LeftMouseButtonReleased) {
                this.State = new MouseState(tmpState.X,
                                            tmpState.Y,
                                            tmpState.ScrollWheelValue,
                                            Microsoft.Xna.Framework.Input.ButtonState.Pressed,
                                            tmpState.MiddleButton,
                                            tmpState.RightButton,
                                            tmpState.XButton1,
                                            tmpState.XButton2);
                // currently unsure if the MouseData and Flags contained any additional information about the button state maybe requires some bitmagic .. (both seem to always be 0 right now?)
                HandleMouseEvent(new MouseEventArgs(MouseEventType.LeftMouseButtonPressed, mouseEvent.PointX, mouseEvent.PointY, mouseEvent.MouseData, mouseEvent.Flags, mouseEvent.Time, mouseEvent.Extra));
            } else if (mouseEvent.EventType == MouseEventType.RightMouseButtonReleased) {
                this.State = new MouseState(tmpState.X,
                                            tmpState.Y,
                                            tmpState.ScrollWheelValue,
                                            tmpState.LeftButton,
                                            tmpState.MiddleButton,
                                            Microsoft.Xna.Framework.Input.ButtonState.Pressed,
                                            tmpState.XButton1,
                                            tmpState.XButton2);
                // currently unsure if the MouseData and Flags contained any additional information about the button state maybe requires some bitmagic .. (both seem to always be 0 right now?)
                HandleMouseEvent(new MouseEventArgs(MouseEventType.RightMouseButtonPressed, mouseEvent.PointX, mouseEvent.PointY, mouseEvent.MouseData, mouseEvent.Flags, mouseEvent.Time, mouseEvent.Extra));
            }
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

            bool leftPressed   = _leftButtonDown || state.LeftButton == ButtonState.Pressed;
            bool rightPressed  = _rightButtonDown || state.RightButton == ButtonState.Pressed;

            _leftButtonDown  = false;
            _rightButtonDown = false;

            bool anyPressed    = leftPressed
                              || rightPressed
                              || state.MiddleButton == ButtonState.Pressed
                              || state.XButton1 == ButtonState.Pressed
                              || state.XButton2 == ButtonState.Pressed;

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
                this.LeftMouseButtonReleased?.Invoke(this, new MouseEventArgs(MouseEventType.LeftMouseButtonReleased));
            }

            if (rightPressed) {
                this.RightMouseButtonReleased?.Invoke(this, new MouseEventArgs(MouseEventType.RightMouseButtonReleased));
            }
        }

        public void UnsetActiveControl() {
            this.ActiveControl = null;
        }

        #region Events

        public event EventHandler<MouseEventArgs> MouseMoved;
        public event EventHandler<MouseEventArgs> LeftMouseButtonPressed;
        public event EventHandler<MouseEventArgs> LeftMouseButtonReleased;
        public event EventHandler<MouseEventArgs> RightMouseButtonPressed;
        public event EventHandler<MouseEventArgs> RightMouseButtonReleased;
        public event EventHandler<MouseEventArgs> MouseWheelScrolled;

        #endregion

    }

}