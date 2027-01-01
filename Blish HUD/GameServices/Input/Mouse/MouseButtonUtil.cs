namespace Blish_HUD.Input {

    /// <summary>
    /// Helper methods for <see cref="MouseButton"/>.
    /// </summary>
    public static class MouseButtonUtil {

        /// <summary>
        /// Returns whether the provided <see cref="MouseButton"/> may be used as a
        /// primary keybinding button. Left and right are reserved for UI interaction.
        /// </summary>
        public static bool IsBindable(MouseButton mouseButton) {
            return mouseButton == MouseButton.Middle
                || mouseButton == MouseButton.XButton1
                || mouseButton == MouseButton.XButton2;
        }

        /// <summary>
        /// Gets a friendly display name for the provided <see cref="MouseButton"/>.
        /// </summary>
        public static string GetFriendlyName(MouseButton mouseButton) {
            switch (mouseButton) {
                case MouseButton.Left:
                    return "Left Mouse";
                case MouseButton.Middle:
                    return "Middle Mouse";
                case MouseButton.Right:
                    return "Right Mouse";
                case MouseButton.XButton1:
                    return "Mouse 4 (XButton1)";
                case MouseButton.XButton2:
                    return "Mouse 5 (XButton2)";
                default:
                    return string.Empty;
            }
        }

    }

}
