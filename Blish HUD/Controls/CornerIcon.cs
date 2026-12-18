using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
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
        private readonly int _slotWidth;

        private const int ICON_POSITION = 10;
        private const int ICON_SIZE     = 30;

        private bool IsBlishMenu => this == GameService.Overlay.BlishMenuIcon;
        private readonly float _idleOpacity;
        private float _hoverTrans;
        public float HoverTrans {
            get => this.Enabled ? _hoverTrans : _idleOpacity;
            set => SetProperty(ref _hoverTrans, value);
        }

        private bool _mouseInHouse = false;
        public bool MouseInHouse {
            get => _mouseInHouse;
            set {
                if (SetProperty(ref _mouseInHouse, value) && (this.DynamicHide || !this.IsBlishMenu)) {
                    Animation.Tweener.Tween(this, new { HoverTrans = (this.MouseInHouse ? 1f : _idleOpacity) }, 0.45f);
                }
            }
        }

        private bool _dynamicHide = false;
        public bool DynamicHide {
            get => _dynamicHide;
            set {
                if (SetProperty(ref _dynamicHide, value)) {
                    float shownOpacity = this.MouseInHouse && this.IsBlishMenu ? 1f : _idleOpacity;
                    Animation.Tweener.Tween(this, new { HoverTrans = (this.DynamicHide ? shownOpacity : 0.0f) }, (this.DynamicHide ? 0.55f : 0.65f)).OnBegin(() => {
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
            
            GameService.Input.Mouse.MouseMoved += (sender, e) => {
                CornerIcon[] cornerIcons = null;

                lock (CornerIcons) {
                    cornerIcons = CornerIcons.ToArray();
                }

                // Mouse.Position is already in logical units. Keep the golem lit
                // across the native menu and any adjacent Blish icon.
                var mouse = Input.Mouse;
                int menuWidth = ICON_SIZE * ICON_POSITION + LeftOffset;
                bool highlightGolem = mouse.CursorIsVisible && (uint)mouse.Position.Y < ICON_SIZE
                    && ((uint)mouse.Position.X < menuWidth || mouse.ActiveControl is CornerIcon);

                // Preserve the existing hover region for third-party icons.
                var scaledMousePos = mouse.Position.ScaleToUi();
                bool highlightModules = scaledMousePos.Y < ICON_SIZE && scaledMousePos.X < menuWidth;
                foreach (var cornerIcon in cornerIcons) {
                    cornerIcon.MouseInHouse = cornerIcon.IsBlishMenu
                        ? highlightGolem
                        : highlightModules;
                }
            };

            GameService.Gw2Mumble.PlayerCharacter.IsInCombatChanged += delegate { UpdateCornerIconDynamicHUDCombatState(); };
            GameService.GameIntegration.Gw2Instance.IsInGameChanged += delegate { UpdateCornerIconDynamicHUDLoadingState(); };
        }

        private static void UpdateCornerIconPositions() {
            List<CornerIcon> sortedIcons = CornerIcons.OrderByDescending((cornerIcon) => cornerIcon.Priority).ToList();

            int horizontalOffset = ICON_SIZE * ICON_POSITION + LeftOffset;

            for (int i = 0; i < CornerIcons.Count; i++) {
                // Anchor the wider golem slot to its old right edge. The first
                // module and every subsequent hit target keep their positions.
                int right = horizontalOffset + ICON_SIZE * (i + 1);
                sortedIcons[i].Location = new Point(right - sortedIcons[i]._slotWidth, 0);
            }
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

        public CornerIcon() : this(0.6f) { }

        internal CornerIcon(float idleOpacity, int slotWidth = ICON_SIZE) {
            _slotWidth  = slotWidth;
            _iconBounds = new Rectangle((slotWidth - ICON_SIZE) / 2, 0, ICON_SIZE, ICON_SIZE);
            _idleOpacity = idleOpacity;
            _hoverTrans  = idleOpacity;

            this.Parent = Graphics.SpriteScreen;
            this.Size   = new Point(_slotWidth, ICON_SIZE);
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

        /// <inheritdoc />
        protected override void OnClick(MouseEventArgs e) {
            Content.PlaySoundEffectByName(@"button-click");

            base.OnClick(e);
        }

        private bool _isLoading = false;

        /// <inheritdoc />
        public override void RecalculateLayout() {
            _isLoading = !string.IsNullOrEmpty(_loadingMessage);
            _size = new Point(_slotWidth, _isLoading ? ICON_SIZE * 2 : ICON_SIZE);
        }

        /// <inheritdoc />
        protected override void OnMouseMoved(MouseEventArgs e) {
            if (_isLoading && _mouseOver && this.RelativeMousePosition.Y >= _iconBounds.Bottom) {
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

            if (this.MouseOver && this.RelativeMousePosition.Y <= _iconBounds.Bottom && this.Enabled) {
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
