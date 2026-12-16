using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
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

        /// <summary>
        /// A snapshot of all currently loaded <see cref="CornerIcon"/>s in the order
        /// they are displayed (exempt icons first, then highest <see cref="Priority"/> first).
        /// </summary>
        public static IReadOnlyList<CornerIcon> All {
            get {
                lock (CornerIcons) {
                    return CornerIcons.OrderByDescending(cornerIcon => cornerIcon.Exempt)
                                      .ThenByDescending(cornerIcon => cornerIcon.OrderPriority ?? cornerIcon.Priority)
                                      .ToList();
                }
            }
        }

        private static readonly Rectangle _standardIconBounds;

        private const int   ICON_POSITION = 10;
        private const int   ICON_SIZE     = 30;
        private const float ICON_TRANS    = 0.6f;
        
        private float _hoverTrans = ICON_TRANS;
        public float HoverTrans {
            get => this.Enabled ? _hoverTrans : ICON_TRANS;
            set => SetProperty(ref _hoverTrans, value);
        }

        private bool _mouseInHouse = false;
        public bool MouseInHouse {
            get => _mouseInHouse;
            set {
                if (SetProperty(ref _mouseInHouse, value)) {
                    Animation.Tweener.Tween(this, new { HoverTrans = (this.MouseInHouse ? 1f : ICON_TRANS) }, 0.45f);
                }
            }
        }

        private bool _dynamicHide = false;
        public bool DynamicHide {
            get => _dynamicHide;
            set {
                if (SetProperty(ref _dynamicHide, value)) {
                    Animation.Tweener.Tween(this, new { HoverTrans = (this.DynamicHide ? ICON_TRANS : 0.0f) }, (this.DynamicHide ? 0.55f : 0.65f)).OnBegin(() => {
                        if (this.DynamicHide && this.ShouldBeVisible) this.Visible = true;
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

        /// <summary>
        /// The name used to identify this <see cref="CornerIcon"/>. Prefers <see cref="IconName"/>
        /// and falls back to <see cref="Control.BasicTooltipText"/>, since some modules only
        /// provide the name through the tooltip.
        /// </summary>
        public string Name {
            get {
                string name = !string.IsNullOrWhiteSpace(_iconName)
                                  ? _iconName
                                  : this.BasicTooltipText;

                return name?.Split('\n')
                            .Select(line => line.Trim())
                            .FirstOrDefault(line => line.Length > 0);
            }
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

        private int? _orderPriority;
        /// <summary>
        /// An optional ordering override (used by the Corner Icons tab) that takes precedence
        /// over <see cref="Priority"/> when sorting. <c>null</c> falls back to <see cref="Priority"/>.
        /// </summary>
        public int? OrderPriority {
            get => _orderPriority;
            set {
                if (SetProperty(ref _orderPriority, value)) {
                    UpdateCornerIconPositions();
                }
            }
        }

        private bool _decluttered;
        /// <summary>
        /// Indicates whether this <see cref="CornerIcon"/> is flagged as decluttered.
        /// Decluttered icons remain registered (and can be shown again), but are not
        /// displayed in the corner icon bar and do not occupy a position in it.
        /// Exempt icons can not be decluttered.
        /// </summary>
        public bool Decluttered {
            get => _decluttered;
            set {
                if (_exempt && value) return;

                if (SetProperty(ref _decluttered, value)) {
                    this.Visible = ShouldBeVisible;

                    UpdateCornerIconPositions();
                }
            }
        }

        private static bool _declutterEnabled = true;
        /// <summary>
        /// Indicates whether corner icons flagged as <see cref="Decluttered"/> should
        /// currently be hidden. When <c>false</c>, all corner icons are shown.
        /// </summary>
        public static bool DeclutterEnabled {
            get => _declutterEnabled;
            set {
                if (_declutterEnabled == value) return;

                _declutterEnabled = value;

                CornerIcon[] cornerIcons;

                lock (CornerIcons) {
                    cornerIcons = CornerIcons.ToArray();
                }

                foreach (CornerIcon cornerIcon in cornerIcons) {
                    cornerIcon.Visible = cornerIcon.ShouldBeVisible;
                }

                UpdateCornerIconPositions();
            }
        }

        private bool ShouldBeVisible => !(_decluttered && _declutterEnabled) && _dynamicHide;

        private bool _exempt;
        /// <summary>
        /// Indicates whether this <see cref="CornerIcon"/> is exempt from actions
        /// such as decluttering and sorting (for example, the Blish HUD icon).
        /// Exempt icons are always displayed first and are never decluttered.
        /// </summary>
        public bool Exempt {
            get => _exempt;
            set {
                if (SetProperty(ref _exempt, value)) {
                    // An exempt icon can never remain decluttered.
                    if (_exempt && _decluttered) {
                        this.Decluttered = false;
                    }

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

        /// <summary>
        /// Occurs when a new <see cref="CornerIcon"/> has been registered.
        /// </summary>
        public static event EventHandler<ValueEventArgs<CornerIcon>> Registered;

        static CornerIcon() {
            CornerIcons = new ObservableCollection<CornerIcon>();

            _standardIconBounds = new Rectangle(0, 0, ICON_SIZE, ICON_SIZE);

            CornerIcons.CollectionChanged += delegate { UpdateCornerIconPositions(); };
            
            GameService.Input.Mouse.MouseMoved += (sender, e) => {
                CornerIcon[] cornerIcons = null;

                lock (CornerIcons) {
                    cornerIcons = CornerIcons.ToArray();
                }

                var scaledMousePos = Input.Mouse.State.Position.ScaleToUi();
                if (scaledMousePos.Y < ICON_SIZE && scaledMousePos.X < ICON_SIZE * ICON_POSITION + LeftOffset) {
                    foreach (var cornerIcon in cornerIcons) {
                        cornerIcon.MouseInHouse = true;
                    }

                    return;
                }

                foreach (var cornerIcon in cornerIcons) {
                    cornerIcon.MouseInHouse = false;
                }
            };

            GameService.Gw2Mumble.PlayerCharacter.IsInCombatChanged += delegate { UpdateCornerIconDynamicHUDCombatState(); };
            GameService.GameIntegration.Gw2Instance.IsInGameChanged += delegate { UpdateCornerIconDynamicHUDLoadingState(); };
        }

        private static void UpdateCornerIconPositions() {
            List<CornerIcon> sortedIcons = CornerIcons.Where(cornerIcon => !(cornerIcon.Decluttered && _declutterEnabled))
                                                      .OrderByDescending(cornerIcon => cornerIcon.Exempt)
                                                      .ThenByDescending(cornerIcon => cornerIcon.OrderPriority ?? cornerIcon.Priority)
                                                      .ToList();

            int horizontalOffset = ICON_SIZE * ICON_POSITION + LeftOffset;

            for (int i = 0; i < sortedIcons.Count; i++) {
                sortedIcons[i].Location = new Point(ICON_SIZE * i + horizontalOffset, 0);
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

        public CornerIcon() {
            this.Parent = Graphics.SpriteScreen;
            this.Size   = new Point(ICON_SIZE, ICON_SIZE);
            this.DynamicHide = true;

            lock (CornerIcons) {
                CornerIcons.Add(this);
            }

            this.DynamicHide = GameService.Overlay.ShouldShowDynamicHUD(GameService.Overlay.DynamicHUDMenuBar);

            Registered?.Invoke(this, new ValueEventArgs<CornerIcon>(this));
        }

        public CornerIcon(AsyncTexture2D icon, string iconName) : this() {
            _icon = icon;

            this.IconName = iconName;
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
            _size = new Point(ICON_SIZE, _isLoading ? ICON_SIZE * 2 : ICON_SIZE);
        }

        /// <inheritdoc />
        protected override void OnMouseMoved(MouseEventArgs e) {
            if (_isLoading && _mouseOver && this.RelativeMousePosition.Y >= _standardIconBounds.Bottom) {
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

            if (this.MouseOver && this.RelativeMousePosition.Y <= _standardIconBounds.Bottom && this.Enabled) {
                spriteBatch.DrawOnCtrl(this, _hoverIcon ?? _icon, _standardIconBounds);
            } else {
                spriteBatch.DrawOnCtrl(this, _icon, _standardIconBounds, Color.White * this.HoverTrans);
            }

            if (_isLoading) {
                LoadingSpinnerUtil.DrawLoadingSpinner(this, spriteBatch, new Rectangle(0, ICON_SIZE, ICON_SIZE, ICON_SIZE));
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
