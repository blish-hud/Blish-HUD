using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Blish_HUD.Content;
using Blish_HUD.Input;
using Blish_HUD.Graphics;

namespace Blish_HUD.Controls {
    public class CornerIcon : Control {

        private static int _leftOffset = 0;
        public static int LeftOffset {
            get => _leftOffset;
            set {
                if (_leftOffset == value) return;

                _leftOffset = value;
                UpdateCornerIconPositions();
            }
        }

        private static ObservableCollection<CornerIcon> CornerIcons { get; }

        private readonly Rectangle _iconBounds;

        private const int   ICON_POSITION = 10;
        private const int   ICON_SIZE     = 30;

        // Three native toolbar slots span 100 logical units. Round the total
        // offset once so additional slots don't accumulate a spacing error.
        internal static int MenuOffset(int slots) => (slots * 100 + 1) / 3;

        private readonly bool _isBlishMenu;
        private int SlotWidth => _isBlishMenu ? MenuOffset(1) : ICON_SIZE;
        private float IdleOpacity => _isBlishMenu ? 0.38f : 0.6f;

        private MouseEventType? _pressedUntil;
        private bool _pressPending;
        private bool _wasInteractive;
        private float _hoverTrans;
        public float HoverTrans {
            get => this.Enabled ? _hoverTrans : IdleOpacity;
            set => SetProperty(ref _hoverTrans, value);
        }

        private bool _mouseInHouse = false;
        public bool MouseInHouse {
            get => _mouseInHouse;
            set {
                if (SetProperty(ref _mouseInHouse, value)) {
                    Animation.Tweener.Tween(this, new { HoverTrans = (this.MouseInHouse ? 1f : IdleOpacity) }, 0.45f);
                }
            }
        }

        private bool _dynamicHide = false;
        public bool DynamicHide {
            get => _dynamicHide;
            set {
                if (SetProperty(ref _dynamicHide, value)) {
                    if (_isBlishMenu) {
                        FadeMenu(value);
                        return;
                    }

                    Animation.Tweener.Tween(this, new { HoverTrans = (this.DynamicHide ? IdleOpacity : 0.0f) }, (this.DynamicHide ? 0.55f : 0.65f)).OnBegin(() => {
                        if (this.DynamicHide) this.Visible = true;
                    }).OnComplete(() => {
                        if (!this.DynamicHide) this.Visible = false;
                    });
                }
            }
        }

        private AsyncTexture2D _icon;
        /// <summary>
        /// The icon shown when the <see cref="CornerIcon"/> is not currently being hovered over.
        /// </summary>
        public AsyncTexture2D Icon {
            get => _icon;
            set => SetProperty(ref _icon, value);
        }

        private AsyncTexture2D _hoverIcon;
        /// <summary>
        /// The icon shown when the <see cref="CornerIcon"/> is hovered over.
        /// </summary>
        public AsyncTexture2D HoverIcon {
            get => _hoverIcon;
            set => SetProperty(ref _hoverIcon, value);
        }

        private string _iconName;
        /// <summary>
        /// The name of the <see cref="CornerIcon"/> that is shown when moused over.
        /// </summary>
        public string IconName {
            get => _iconName;
            set => SetProperty(ref _iconName, value);
        }

        private int? _priority;
        /// <summary>
        /// <see cref="CornerIcon"/>s are sorted by priority so that, from left to right, priority goes from the highest to lowest.
        /// </summary>
        public int Priority {
            get => _priority ?? (_icon?.GetHashCode() ?? 0);
            set {
                if (SetProperty(ref _priority, value)) {
                    UpdateCornerIconPositions();
                }
            }
        }

        private string _loadingMessage;
        /// <summary>
        /// If defined, a loading spinner is shown below the <see cref="CornerIcon"/> and this text will be
        /// shown in a tooltip when the loading spinner is moused over.
        /// </summary>
        public string LoadingMessage {
            get => _loadingMessage;
            set {
                if (SetProperty(ref _loadingMessage, value, true) && _mouseOver) {
                    this.BasicTooltipText = _loadingMessage;
                }
            }
        }

        static CornerIcon() {
            CornerIcons = new ObservableCollection<CornerIcon>();

            CornerIcons.CollectionChanged += delegate { UpdateCornerIconPositions(); };
            
            // The context menu may receive the release after a right-button press.
            Input.Mouse.LeftMouseButtonReleased  += ReleaseMenuPress;
            Input.Mouse.RightMouseButtonReleased += ReleaseMenuPress;

            GameService.Input.Mouse.MouseMoved += (sender, e) => {
                CornerIcon[] cornerIcons;
                lock (CornerIcons) {
                    cornerIcons = CornerIcons.ToArray();
                }

                // Keep the existing hover region for module icons.
                var scaledMousePos = Input.Mouse.State.Position.ScaleToUi();
                bool overMenu = scaledMousePos.Y < ICON_SIZE && scaledMousePos.X < ICON_SIZE * ICON_POSITION + LeftOffset;
                foreach (var cornerIcon in cornerIcons) {
                    if (!cornerIcon._isBlishMenu) cornerIcon.MouseInHouse = overMenu;
                }
            };

            GameService.Gw2Mumble.PlayerCharacter.IsInCombatChanged += delegate { UpdateCornerIconDynamicHUDCombatState(); };
            GameService.GameIntegration.Gw2Instance.IsInGameChanged += delegate { UpdateCornerIconDynamicHUDLoadingState(); };
        }

        private static void UpdateCornerIconPositions() {
            List<CornerIcon> sortedIcons = CornerIcons.OrderByDescending((cornerIcon) => cornerIcon.Priority).ToList();

            int horizontalOffset = ICON_SIZE * ICON_POSITION + LeftOffset;

            foreach (var icon in sortedIcons) {
                icon.Location = new Point(horizontalOffset, 0);
                horizontalOffset += icon.SlotWidth;
            }
        }

        private static float _toolbarOpacity = 1f;
        private static bool _toolbarHidden;

        // Mumble signals map opening before the native fade and map closing
        // only after it. Some cinematics pause Mumble without opening the map.
        internal static void UpdateGameVisibility(bool mapOpen, bool hudHidden, double tickAgeMs, double elapsedMs) {
            bool paused = tickAgeMs >= 150;
            bool hidden = mapOpen || hudHidden || paused;

            if (hudHidden || paused) {
                _toolbarOpacity = 0f;
            } else if (mapOpen) {
                _toolbarOpacity = (float)System.Math.Max(0, _toolbarOpacity - elapsedMs / 530);
            } else {
                _toolbarOpacity = (float)System.Math.Min(1, _toolbarOpacity + elapsedMs / 90);
            }

            if (_toolbarHidden == hidden) return;
            _toolbarHidden = hidden;
            if (hidden && Input.Mouse.ActiveControl is CornerIcon) Input.Mouse.RecalculateActiveControl();
        }

        public static void UpdateCornerIconDynamicHUDCombatState() {
            UpdateCornerIconsDynamicHUDVisibility();
        }

        public static void UpdateCornerIconDynamicHUDLoadingState() {
            UpdateCornerIconsDynamicHUDVisibility();
        }

        private static void UpdateCornerIconsDynamicHUDVisibility() {
            bool shouldShow = GameService.Overlay.ShouldShowDynamicHUD(GameService.Overlay.DynamicHUDMenuBar);

            foreach (var cornerIcon in CornerIcons) {
                cornerIcon.DynamicHide = shouldShow;
            }
        }

        public CornerIcon() : this(isBlishMenu: false) { }

        internal CornerIcon(bool isBlishMenu) {
            _isBlishMenu = isBlishMenu;
            _hoverTrans = IdleOpacity;
            // The stock golem sits slightly high in its transparent margins.
            _iconBounds = new Rectangle((SlotWidth - ICON_SIZE) / 2, isBlishMenu ? 1 : 0, ICON_SIZE, ICON_SIZE);

            this.Parent = Graphics.SpriteScreen;
            this.Size   = new Point(SlotWidth, ICON_SIZE);
            this.DynamicHide = true;

            lock (CornerIcons) {
                CornerIcons.Add(this);
            }

            this.DynamicHide = GameService.Overlay.ShouldShowDynamicHUD(GameService.Overlay.DynamicHUDMenuBar);
        }

        public CornerIcon(AsyncTexture2D icon, string iconName) : this() {
            _icon     = icon;
            _iconName = iconName;
        }

        public CornerIcon(AsyncTexture2D icon, AsyncTexture2D hoverIcon, string iconName) : this(icon, iconName) {
            _hoverIcon = hoverIcon;
        }

        // Fade the whole control independently of the hover tween. This also
        // fades the large hover texture when the pointer stays over the menu.
        private void FadeMenu(bool show) {
            if (show) {
                this.Visible = true;
            } else {
                CancelPress();
                _wasInteractive = false;
                if (Input.Mouse.ActiveControl == this) Input.Mouse.RecalculateActiveControl();
            }

            Animation.Tweener.Tween(this, new { Opacity = show ? 1f : 0f }, show ? 0.55f : 0.65f)
                     .OnComplete(() => {
                         if (!this.DynamicHide) this.Visible = false;
                     });
        }

        /// <inheritdoc />
        protected override CaptureType CapturesInput() {
            return _toolbarHidden || (_isBlishMenu && !this.DynamicHide) ? CaptureType.None : base.CapturesInput();
        }

        /// <inheritdoc />
        public override Control TriggerMouseInput(MouseEventType mouseEventType, MouseState ms) {
            // A module can override CapturesInput independently of the toolbar.
            return _toolbarHidden ? null : base.TriggerMouseInput(mouseEventType, ms);
        }

        /// <inheritdoc />
        public override void Draw(SpriteBatch spriteBatch, Rectangle drawBounds, Rectangle scissor) {
            if (_toolbarOpacity <= 0f) return;

            // Apply the fade to custom icon painting as well. Preserve the
            // module's own opacity and any concurrent Dynamic HUD animation.
            float original = _opacity;
            try {
                _opacity *= _toolbarOpacity;
                base.Draw(spriteBatch, drawBounds, scissor);
            } finally {
                _opacity = original;
            }
        }

        /// <inheritdoc />
        public override void DoUpdate(GameTime gameTime) {
            base.DoUpdate(gameTime);
            if (_toolbarHidden) {
                _wasInteractive = false;
                if (_mouseOver) {
                    _mouseOver = false;
                    OnMouseLeft(new MouseEventArgs(MouseEventType.MouseLeft));
                }
                return;
            }
            if (!_isBlishMenu || !this.DynamicHide) return;

            var mouse = Input.Mouse;
            // Mouse.Position is already in logical UI units.
            int menuWidth = ICON_SIZE * ICON_POSITION + LeftOffset;
            int x = mouse.Position.X;
            bool inRow = (uint)mouse.Position.Y < ICON_SIZE;
            bool interactive = mouse.CursorIsVisible && GameService.GameIntegration.Gw2Instance.Gw2HasFocus;
            if (!interactive) {
                CancelPress();
            } else if (!_wasInteractive && mouse.ActiveControl == null && inRow
                       && x >= menuWidth && x < menuWidth + SlotWidth + (CornerIcons.Count - 1) * ICON_SIZE) {
                // The menu or a neighboring icon can return under a stationary pointer.
                mouse.RecalculateActiveControl();
            }
            _wasInteractive = interactive;

            this.MouseInHouse = interactive && inRow && ((x >= 0 && x < menuWidth) || mouse.ActiveControl is CornerIcon);
        }

        private void BeginMenuPress(MouseEventType release) {
            if (_toolbarHidden || !_isBlishMenu || !this.Enabled || !this.DynamicHide || (uint)this.RelativeMousePosition.Y >= ICON_SIZE) return;

            _pressedUntil = release;
            // A quick tap can finish between draws. Keep one frame of feedback.
            _pressPending = true;
        }

        private static void ReleaseMenuPress(object sender, MouseEventArgs e) {
            var menu = GameService.Overlay.BlishMenuIcon;
            if (menu?._pressedUntil == e.EventType) menu._pressedUntil = null;
        }

        private void CancelPress() {
            _pressedUntil = null;
            _pressPending = false;
        }

        /// <inheritdoc />
        protected override void OnLeftMouseButtonPressed(MouseEventArgs e) {
            BeginMenuPress(MouseEventType.LeftMouseButtonReleased);
            base.OnLeftMouseButtonPressed(e);
        }

        /// <inheritdoc />
        protected override void OnRightMouseButtonPressed(MouseEventArgs e) {
            BeginMenuPress(MouseEventType.RightMouseButtonReleased);
            base.OnRightMouseButtonPressed(e);
        }

        /// <inheritdoc />
        protected override void OnMouseLeft(MouseEventArgs e) {
            CancelPress();
            base.OnMouseLeft(e);
        }

        /// <inheritdoc />
        protected override void OnClick(MouseEventArgs e) {
            Content.PlaySoundEffectByName(@"button-click");

            base.OnClick(e);
        }

        private bool _isLoading = false;

        /// <inheritdoc />
        public override void RecalculateLayout() {
            _isLoading = !string.IsNullOrEmpty(_loadingMessage);
            _size = new Point(SlotWidth, _isLoading ? ICON_SIZE * 2 : ICON_SIZE);
        }

        /// <inheritdoc />
        protected override void OnMouseMoved(MouseEventArgs e) {
            if (_isLoading && _mouseOver && this.RelativeMousePosition.Y >= ICON_SIZE) {
                this.BasicTooltipText = _loadingMessage;
            } else if (this.Tooltip == null) {
                this.BasicTooltipText = _iconName;
            }

            base.OnMouseMoved(e);
        }

        // TODO: Use a shader to replace "HoverIcon"
        /// <inheritdoc />
        protected override void Paint(SpriteBatch spriteBatch, Rectangle bounds) {
            if (_icon == null) return;

            bool hovered = this.MouseOver && this.RelativeMousePosition.Y <= ICON_SIZE && this.Enabled;
            if (_isBlishMenu && this.DynamicHide && (!_wasInteractive || Input.Mouse.ActiveControl != this)) hovered = false;
            if (!hovered && (_pressedUntil.HasValue || _pressPending)) CancelPress();

            if (_pressedUntil.HasValue || _pressPending) {
                spriteBatch.DrawOnCtrl(this, _icon, _iconBounds, new Color(215, 215, 215));
                _pressPending = false;
            } else if (hovered) {
                spriteBatch.DrawOnCtrl(this, _hoverIcon ?? _icon, _iconBounds);
            } else {
                spriteBatch.DrawOnCtrl(this, _icon, _iconBounds, Color.White * this.HoverTrans);
            }

            if (_isLoading) {
                LoadingSpinnerUtil.DrawLoadingSpinner(this, spriteBatch, new Rectangle(_iconBounds.X, ICON_SIZE, ICON_SIZE, ICON_SIZE));
            }
        }

        /// <inheritdoc />
        protected override void DisposeControl() {
            lock (CornerIcons) {
                CornerIcons.Remove(this);
            }
        }

    }
}
