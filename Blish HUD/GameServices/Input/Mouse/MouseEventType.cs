namespace Blish_HUD.Input {

    public enum MouseEventType {

        /// <summary>
        /// Occurs when the mouse has moved.
        /// </summary>
        MouseMoved = 512,

        /// <summary>
        /// Occurs when the left-mouse button is pressed.
        /// </summary>
        LeftMouseButtonPressed = 513,

        /// <summary>
        /// Occurs when the left-mouse button is released.
        /// </summary>
        LeftMouseButtonReleased = 514,

        /// <summary>
        /// Occurs when the right-mouse button is pressed.
        /// </summary>
        RightMouseButtonPressed = 516,

        /// <summary>
        /// Occurs when the right-mouse button is released.
        /// </summary>
        RightMouseButtonReleased = 517,

        /// <summary>
        /// Occurs when the middle-mouse button is pressed.
        /// </summary>
        MiddleMouseButtonPressed = 519,

        /// <summary>
        /// Occurs when the middle-mouse button is released.
        /// </summary>
        MiddleMouseButtonReleased = 520,

        /// <summary>
        /// Occurs when the mouse-wheel is scrolled.
        /// </summary>
        MouseWheelScrolled = 522,

        /// <summary>
        /// Occurs when the mouse enters the bounds of the control.
        /// </summary>
        /// <remarks>
        /// Exclusive to mouse events on <see cref="Controls"/>.
        /// </remarks>
        MouseEntered = 523,

        /// <summary>
        /// Occurs when the mouse leaves the bounds of the control.
        /// </summary>
        /// <remarks>
        /// Exclusive to mouse events on <see cref="Controls"/>.
        /// </remarks>
        MouseLeft = 524,

        /// <summary>
        /// Occurs when the first extended mouse button (mouse button 4 / XButton1) is pressed.
        /// </summary>
        XButton1Pressed = 600,

        /// <summary>
        /// Occurs when the first extended mouse button (mouse button 4 / XButton1) is released.
        /// </summary>
        XButton1Released = 601,

        /// <summary>
        /// Occurs when the second extended mouse button (mouse button 5 / XButton2) is pressed.
        /// </summary>
        XButton2Pressed = 602,

        /// <summary>
        /// Occurs when the second extended mouse button (mouse button 5 / XButton2) is released.
        /// </summary>
        XButton2Released = 603

    }

}
