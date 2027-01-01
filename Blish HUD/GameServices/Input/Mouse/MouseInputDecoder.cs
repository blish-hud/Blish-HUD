namespace Blish_HUD.Input {

    /// <summary>
    /// Decodes raw Win32 mouse messages and mouse hook data into <see cref="MouseEventType"/> values.
    /// </summary>
    internal static class MouseInputDecoder {

        private const int WM_MOUSEMOVE    = 0x0200;
        private const int WM_LBUTTONDOWN  = 0x0201;
        private const int WM_LBUTTONUP    = 0x0202;
        private const int WM_RBUTTONDOWN  = 0x0204;
        private const int WM_RBUTTONUP    = 0x0205;
        private const int WM_MBUTTONDOWN  = 0x0207;
        private const int WM_MBUTTONUP    = 0x0208;
        private const int WM_MOUSEWHEEL   = 0x020A;
        private const int WM_XBUTTONDOWN  = 0x020B;
        private const int WM_XBUTTONUP    = 0x020C;

        private const int XBUTTON1 = 1;
        private const int XBUTTON2 = 2;

        /// <summary>
        /// Converts a raw Win32 mouse message and its <c>MouseData</c> into a canonical
        /// <see cref="MouseEventType"/>. Raw messages must not be cast directly because
        /// <c>WM_XBUTTONDOWN</c>/<c>WM_XBUTTONUP</c> encode the X button in <c>MouseData</c>
        /// and their raw values overlap with synthetic enum values such as <see cref="MouseEventType.MouseEntered"/>.
        /// </summary>
        public static MouseEventType DecodeEventType(int rawEventType, int mouseData) {
            switch (rawEventType) {
                case WM_MOUSEMOVE:
                    return MouseEventType.MouseMoved;
                case WM_LBUTTONDOWN:
                    return MouseEventType.LeftMouseButtonPressed;
                case WM_LBUTTONUP:
                    return MouseEventType.LeftMouseButtonReleased;
                case WM_RBUTTONDOWN:
                    return MouseEventType.RightMouseButtonPressed;
                case WM_RBUTTONUP:
                    return MouseEventType.RightMouseButtonReleased;
                case WM_MBUTTONDOWN:
                    return MouseEventType.MiddleMouseButtonPressed;
                case WM_MBUTTONUP:
                    return MouseEventType.MiddleMouseButtonReleased;
                case WM_MOUSEWHEEL:
                    return MouseEventType.MouseWheelScrolled;
                case WM_XBUTTONDOWN:
                    return GetXButton(mouseData) == XBUTTON2
                               ? MouseEventType.XButton2Pressed
                               : MouseEventType.XButton1Pressed;
                case WM_XBUTTONUP:
                    return GetXButton(mouseData) == XBUTTON2
                               ? MouseEventType.XButton2Released
                               : MouseEventType.XButton1Released;
                default:
                    return (MouseEventType)rawEventType;
            }
        }

        private static int GetXButton(int mouseData) {
            return (mouseData >> 16) & 0xFFFF;
        }

        /// <summary>
        /// Gets the <see cref="MouseButton"/> associated with a press or release <see cref="MouseEventType"/>.
        /// </summary>
        public static MouseButton GetButton(MouseEventType eventType) {
            switch (eventType) {
                case MouseEventType.LeftMouseButtonPressed:
                case MouseEventType.LeftMouseButtonReleased:
                    return MouseButton.Left;
                case MouseEventType.MiddleMouseButtonPressed:
                case MouseEventType.MiddleMouseButtonReleased:
                    return MouseButton.Middle;
                case MouseEventType.RightMouseButtonPressed:
                case MouseEventType.RightMouseButtonReleased:
                    return MouseButton.Right;
                case MouseEventType.XButton1Pressed:
                case MouseEventType.XButton1Released:
                    return MouseButton.XButton1;
                case MouseEventType.XButton2Pressed:
                case MouseEventType.XButton2Released:
                    return MouseButton.XButton2;
                default:
                    return MouseButton.None;
            }
        }

        /// <summary>
        /// Maps a button release event to its corresponding button press event.
        /// </summary>
        public static bool TryGetPressedEventType(MouseEventType releasedEventType, out MouseEventType pressedEventType) {
            switch (releasedEventType) {
                case MouseEventType.LeftMouseButtonReleased:
                    pressedEventType = MouseEventType.LeftMouseButtonPressed;
                    return true;
                case MouseEventType.RightMouseButtonReleased:
                    pressedEventType = MouseEventType.RightMouseButtonPressed;
                    return true;
                case MouseEventType.MiddleMouseButtonReleased:
                    pressedEventType = MouseEventType.MiddleMouseButtonPressed;
                    return true;
                case MouseEventType.XButton1Released:
                    pressedEventType = MouseEventType.XButton1Pressed;
                    return true;
                case MouseEventType.XButton2Released:
                    pressedEventType = MouseEventType.XButton2Pressed;
                    return true;
                default:
                    pressedEventType = MouseEventType.MouseMoved;
                    return false;
            }
        }

    }

}
