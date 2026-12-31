using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Blish_HUD.Input;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Blish_HUD.Controls {

    /// <summary>
    /// A control that is capable of having child controls that are drawn when the container is drawn.
    /// Classes that inherit should be packaged controls that that manage their own controls internally.
    /// </summary>
    public abstract class Container : Control, IEnumerable<Control> {

        public event EventHandler<ChildChangedEventArgs> ChildAdded;
        public event EventHandler<ChildChangedEventArgs> ChildRemoved;

        public event EventHandler<RegionChangedEventArgs> ContentResized;

        protected ControlCollection<Control> _children;

        [Newtonsoft.Json.JsonIgnore]
        public ControlCollection<Control> Children => _children;

        // Reused every frame so that updating, painting, and handling input for child controls don't allocate
        private Control[] _updateBuffer = Array.Empty<Control>();
        private Control[] _paintBuffer  = Array.Empty<Control>();
        private ulong[]   _paintOrder   = Array.Empty<ulong>();
        private Control[] _inputBuffer  = Array.Empty<Control>();
        private ulong[]   _inputOrder   = Array.Empty<ulong>();

        protected Container() {
            _children = new ControlCollection<Control>();
        }

        protected virtual void OnChildAdded(ChildChangedEventArgs e) {
            this.ChildAdded?.Invoke(this, e);
        }

        protected virtual void OnChildRemoved(ChildChangedEventArgs e) {
            this.ChildRemoved?.Invoke(this, e);
        }

        protected virtual void OnContentResized(RegionChangedEventArgs e) {
            this.ContentResized?.Invoke(this, e);
        }

        protected override void OnResized(ResizedEventArgs e) {
            base.OnResized(e);

            /* ContentRegion defaults to match our control size until one is manually set,
               so we do squeeze in OnPropertyChanged for it if the control hasn't had a
               ContentRegion specified and then resizes */
            if (!_contentRegion.HasValue) {
                OnPropertyChanged(nameof(this.ContentRegion));

                OnContentResized(new RegionChangedEventArgs(new Rectangle(Point.Zero, e.PreviousSize),
                                                            new Rectangle(Point.Zero, e.CurrentSize)));
            }
        }

        protected Rectangle? _contentRegion;
        public Rectangle ContentRegion {
            get => _contentRegion ?? new Rectangle(Point.Zero, this.Size);
            protected set {
                var previousRegion = this.ContentRegion;

                if (SetProperty(ref _contentRegion, value, true)) {
                    OnContentResized(new RegionChangedEventArgs(previousRegion, this.ContentRegion));
                }
            }
        }

        protected Point _contentBounds = Point.Zero;
        public Point ContentBounds => _contentBounds;
        
        private int _verticalScrollOffset;

        /// <summary>
        /// Indicates the vertical offset used when rendering the child <see cref="Control"/>s within the <see cref="ContentRegion"/>.
        /// </summary>
        public int VerticalScrollOffset {
            get => _verticalScrollOffset;
            set { 
                if (SetProperty(ref _verticalScrollOffset, value) && this.MouseOver) {
                    Input.Mouse.RecalculateActiveControl();
                } 
            }
        }

        private int _horizontalScrollOffset;

        /// <summary>
        /// Indicates the horizontal offset used when rendering the child <see cref="Control"/>s within the <see cref="ContentRegion"/>.
        /// </summary>
        public int HorizontalScrollOffset {
            get => _horizontalScrollOffset;
            set {
                if (SetProperty(ref _horizontalScrollOffset, value) && this.MouseOver) {
                    Input.Mouse.RecalculateActiveControl();
                }
            }
        }

        private SizingMode _widthSizingMode = SizingMode.Standard;

        /// <summary>
        /// Determines how the width of this
        /// <see cref="Container"/> should be handled.
        /// </summary>
        public virtual SizingMode WidthSizingMode {
            get => _widthSizingMode;
            set => SetProperty(ref _widthSizingMode, value);
        }

        private SizingMode _heightSizingMode = SizingMode.Standard;

        /// <summary>
        /// Determines how the height of this
        /// <see cref="Container"/> should be handled.
        /// </summary>
        public virtual SizingMode HeightSizingMode {
            get => _heightSizingMode;
            set => SetProperty(ref _heightSizingMode, value);
        }
        
        private Point _autoSizePadding = Point.Zero;

        /// <summary>
        /// If <see cref="HeightSizingMode"/> or <see cref="WidthSizingMode"/> is set to
        /// <see cref="SizingMode.AutoSize"/>, then <see cref="AutoSizePadding"/> is
        /// added to the size.
        /// </summary>
        public Point AutoSizePadding {
            get => _autoSizePadding;
            set => SetProperty(ref _autoSizePadding, value);
        }

        protected override CaptureType CapturesInput() => CaptureType.Mouse | CaptureType.MouseWheel;

        /// <summary>
        /// Returns all descendant <see cref="Control"/>s of this <see cref="Container"/>.
        /// </summary>
        public IEnumerable<Control> GetDescendants() {
            // Breadth-first unrolling without the inefficiency of recursion.
            var remainingChildren = new Queue<Control>(this.Children.ToArray());

            while (remainingChildren.Count > 0) {
                var child = remainingChildren.Dequeue();
                yield return child;

                if (child is Container container) {
                    foreach (var containerChild in container) {
                        remainingChildren.Enqueue(containerChild);
                    }
                }
            }
        }

        /// <summary>
        /// Returns all child <see cref="Control"/>s of this <see cref="Container"/> of type <typeparamref name="T"/>.
        /// </summary>
        public IEnumerable<T> GetChildrenOfType<T>() {
            foreach (var child in this.Children.ToArray()) {
                if (child is T tChild) {
                    yield return tChild;
                }
            }
        }

        /// <summary>
        /// Attempts to add the provided <see cref="Control"/> as a child of the <see cref="Container"/>.
        /// Adding a control this way does not update the <see cref="Control"/>'s <see cref="Control.Parent"/> making it unsuitable for most situations.
        /// </summary>
        public bool AddChild(Control child) {
            if (_children.Contains(child)) return true;

            var resultingChildren = _children.ToList();
            resultingChildren.Add(child);

            var evRes = new ChildChangedEventArgs(this, child, true, resultingChildren);
            OnChildAdded(evRes);

            if (evRes.Cancel) return false;

            _children.Add(child);

            Invalidate();

            return true;
        }

        /// <summary>
        /// Attempts to remove the provided <see cref="Control"/> from the children of this <see cref="Container"/>.
        /// Removing a control this way does not update the <see cref="Control"/>'s <see cref="Control.Parent"/> making it unsuitable for most situations.
        /// </summary>
        public bool RemoveChild(Control child) {
            if (!_children.Contains(child)) return true;

            var resultingChildren = _children.ToList();
            resultingChildren.Remove(child);

            var evRes = new ChildChangedEventArgs(this, child, false, resultingChildren);
            OnChildRemoved(evRes);

            if (evRes.Cancel) return false;

            _children.Remove(child);

            Invalidate();

            return true;
        }

        /// <summary>
        /// Safely clears all child <see cref="Control"/> from this <see cref="Container"/>.
        /// </summary>
        /// <returns>true, if all children could be removed; false, if one (or more) children refused to be removed.</returns>
        public bool ClearChildren() {
            var childrenArr = _children.ToArray();
            foreach (var child in childrenArr) {
                child.Parent = null;
            }

            return _children.IsEmpty;
        }

        public override Control TriggerMouseInput(MouseEventType mouseEventType, MouseState ms) {
            Control thisResult  = null;
            Control childResult = null;

            if (CapturesInput() != CaptureType.None) {
                thisResult = base.TriggerMouseInput(mouseEventType, ms);
            }

            // Match the clipping used in PaintChildren
            bool mouseInContentRegion = this.ContentRegion.ToBounds(this.AbsoluteBounds).Contains(ms.Position);

            int count = _children.CopyToBuffer(ref _inputBuffer);

            try {
                // TopMost first and later children first on ties
                EnsureCapacity(ref _inputOrder, count);

                for (int i = 0; i < count; i++) {
                    _inputOrder[i] = ~ZIndexSortKey(_inputBuffer[i].ZIndex, i);
                }

                Array.Sort(_inputOrder, 0, count);

                for (int i = 0; i < count; i++) {
                    var childControl = _inputBuffer[(int)(uint)~_inputOrder[i]];

                    if (childControl.Visible
                     && childControl.AbsoluteBounds.Contains(ms.Position)
                     && (mouseInContentRegion || !childControl.ClipsBounds)) {
                        childResult = childControl.TriggerMouseInput(mouseEventType, ms);

                        if (childResult != null) {
                            if ((childResult.Captures & CaptureType.Filter) != CaptureType.Filter) {
                                break;
                            }

                            // Child has Filter flag so we have to pretend we didn't see it
                            childResult = null;
                        }
                    }
                }
            } finally {
                Array.Clear(_inputBuffer, 0, count);
            }

            return childResult ?? thisResult;
        }

        public virtual void UpdateContainer(GameTime gameTime) { /* NOOP */ }

        private int GetUpdatedSizing(SizingMode sizingMode, int currentSize, int maxSize, int fillSize) {
            switch (sizingMode) {
                default:
                case SizingMode.Standard:
                    return currentSize;
                case SizingMode.AutoSize:
                    return maxSize;
                case SizingMode.Fill:
                    return fillSize;
            }
        }

        public sealed override void DoUpdate(GameTime gameTime) {
            UpdateContainer(gameTime);

            int count = _children.CopyToBuffer(ref _updateBuffer);

            try {
                // GetControlBounds skips empty slots, so this is safe
                _contentBounds = ControlUtil.GetControlBounds(_updateBuffer);

                // Update our size based on the sizing mode
                var parent = this.Parent;
                if (parent != null) {
                    this.Size = new Point(GetUpdatedSizing(this.WidthSizingMode,
                                                          this.Width,
                                                          _contentBounds.X           + (this.Width - this.ContentRegion.Width) + _autoSizePadding.X,
                                                          parent.ContentRegion.Width - this.Left),
                                          GetUpdatedSizing(this.HeightSizingMode,
                                                          this.Height,
                                                          _contentBounds.Y            + (this.Height - this.ContentRegion.Height) + _autoSizePadding.Y,
                                                          parent.ContentRegion.Height - this.Top));
                }

                // Update our children
                for (int i = 0; i < count; i++) {
                    var childControl = _updateBuffer[i];

                    // Update child if it is visible or if it hasn't rendered yet (needs a first time calc)
                    if (childControl.Visible || childControl.LayoutState != LayoutState.Ready) {
                        childControl.Update(gameTime);
                    }
                }
            } finally {
                Array.Clear(_updateBuffer, 0, count);
            }
        }

        protected sealed override void Paint(SpriteBatch spriteBatch, Rectangle bounds) {
            var controlScissor = spriteBatch.GraphicsDevice.ScissorRectangle.ScaleBy(1 / Graphics.UIScaleMultiplier);

            // Draw container background
            PaintBeforeChildren(spriteBatch, bounds);

            spriteBatch.End();

            PaintChildren(spriteBatch, bounds, controlScissor);

            // Restore scissor
            spriteBatch.GraphicsDevice.ScissorRectangle = controlScissor.ScaleBy(Graphics.UIScaleMultiplier);

            spriteBatch.Begin(this.SpriteBatchParameters);

            PaintAfterChildren(spriteBatch, bounds);
        }

        public virtual void PaintBeforeChildren(SpriteBatch spriteBatch, Rectangle bounds) { /* NOOP */ }

        protected void PaintChildren(SpriteBatch spriteBatch, Rectangle bounds, Rectangle scissor) {
            var contentScissor = Rectangle.Intersect(scissor, ContentRegion.ToBounds(this.AbsoluteBounds));
            
            int count = _children.CopyToBuffer(ref _paintBuffer);

            try {
                // Lowest first with ties kept in child order
                EnsureCapacity(ref _paintOrder, count);

                for (int i = 0; i < count; i++) {
                    _paintOrder[i] = ZIndexSortKey(_paintBuffer[i].ZIndex, i);
                }

                Array.Sort(_paintOrder, 0, count);

                // Render each visible child
                for (int i = 0; i < count; i++) {
                    var childControl = _paintBuffer[(int)(uint)_paintOrder[i]];

                    if (childControl.Visible && childControl.LayoutState != LayoutState.SkipDraw) {
                        var childBounds = new Rectangle(Point.Zero, childControl.Size);

                        if (childControl.AbsoluteBounds.Intersects(contentScissor) || !childControl.ClipsBounds) {
                            childControl.Draw(spriteBatch, childBounds, contentScissor);
                        }
                    }
                }
            } finally {
                Array.Clear(_paintBuffer, 0, count);
            }
        }

        private static ulong ZIndexSortKey(int zIndex, int index) => ((ulong)((uint)zIndex ^ 0x80000000u) << 32) | (uint)index;

        private static void EnsureCapacity(ref ulong[] buffer, int count) {
            if (buffer.Length < count) {
                buffer = new ulong[count + 8];
            }
        }

        public virtual void PaintAfterChildren(SpriteBatch spriteBatch, Rectangle bounds) { /* NOOP */ }

        protected override void DisposeControl() {
            foreach (var descendant in GetDescendants()) {
                descendant.Dispose();
            }

            base.DisposeControl();
        }

        #region IEnumerable Implementation

        public IEnumerator<Control> GetEnumerator() {
            return _children.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() {
            return this.GetEnumerator();
        }

        #endregion

    }
}