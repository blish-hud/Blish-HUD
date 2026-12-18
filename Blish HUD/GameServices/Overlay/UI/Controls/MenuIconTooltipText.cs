using System;
using Blish_HUD.Controls;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoGame.Extended.BitmapFonts;

namespace Blish_HUD.Overlay.UI.Controls {
    // Keep Blish's tooltip frame and positioning, but draw the two lines at
    // native pixel sizes so fractional UI scales don't soften the glyphs.
    internal sealed class MenuIconTooltipText : Control {
        private static readonly ContentService.FontSize[] FontSizes =
            (ContentService.FontSize[])Enum.GetValues(typeof(ContentService.FontSize));

        private readonly CornerIcon _icon;
        private string _text, _title, _hint;
        private BitmapFont _titleFont, _hintFont;
        private float _scale;
        private int _inset, _hintTop;

        internal MenuIconTooltipText(CornerIcon icon) {
            _icon = icon;
            this.SpriteBatchParameters = new SpriteBatchParameters(transformMatrix: Matrix.Identity);
            Measure();
        }

        private static BitmapFont GetFont(float pixels) {
            var size = FontSizes[0];
            foreach (var candidate in FontSizes) {
                if (Math.Abs((int)candidate - pixels) > Math.Abs((int)size - pixels)) break;
                size = candidate;
            }
            return Content.GetFont(ContentService.FontFace.Menomonia, size, ContentService.FontStyle.Regular);
        }

        public override void DoUpdate(GameTime gameTime) => Measure();

        private void Measure() {
            float scale = Graphics.UIScaleMultiplier;
            string text = _icon.IconName ?? string.Empty;
            if (scale == _scale && text == _text) return;

            _scale = scale;
            _text = text;
            int split = text.IndexOf('\n');
            _title = split < 0 ? text : text.Substring(0, split).TrimEnd();
            _hint = split < 0 ? string.Empty : text.Substring(split).TrimStart();

            _titleFont = GetFont(16 * scale);
            _hintFont = GetFont(14 * scale);
            var title = _titleFont.MeasureString(_title);
            var hint = _hintFont.MeasureString(_hint);
            _inset = (int)Math.Round(3 * scale);
            _hintTop = (int)Math.Ceiling(title.Height) + (_hint.Length == 0 ? 0 : (int)Math.Round(2 * scale));

            this.Size = new Point((int)Math.Ceiling((Math.Max(title.Width, hint.Width) + 2 * _inset) / scale),
                                  (int)Math.Ceiling((_inset + _hintTop + hint.Height + 1) / scale));
        }

        protected override void Paint(SpriteBatch spriteBatch, Rectangle bounds) {
            var origin = this.AbsoluteBounds.Location;
            var position = new Vector2((int)Math.Floor(origin.X * _scale) + _inset,
                                       (int)Math.Floor(origin.Y * _scale) + (int)Math.Round(1.5f * _scale));
            float opacity = this.AbsoluteOpacity();
            DrawLine(_titleFont, _title, Color.White);
            position.Y += _hintTop;
            DrawLine(_hintFont, _hint, new Color(222, 226, 229));

            void DrawLine(BitmapFont font, string text, Color color) {
                if (text.Length == 0) return;
                spriteBatch.DrawString(font, text, position + Vector2.One, Color.Black * opacity);
                spriteBatch.DrawString(font, text, position, color * opacity);
            }
        }
    }
}
