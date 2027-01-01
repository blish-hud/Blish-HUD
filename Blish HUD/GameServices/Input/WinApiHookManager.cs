using System;
using System.Threading;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace Blish_HUD.Input {

    internal class WinApiHookManager : IHookManager {

        private static readonly Logger Logger = Logger.GetLogger<WinApiHookManager>();

        private readonly IMouseHookManager    mouseHookManager;
        private readonly IKeyboardHookManager keyboardHookManager;
        private readonly AutoResetEvent       inputHookEvent = new AutoResetEvent(false);
        private volatile bool                 stopRequested  = false;
        private          Thread               thread;
        private volatile bool                 inputSuccessful = false;

        public WinApiHookManager() {
            mouseHookManager    = new WinApiMouseHookManager();
            keyboardHookManager = new WinApiKeyboardHookManager();
        }

        public void Load() { /* NOOP */ }

        public void Unload() => DisableHook();

        public bool EnableHook() {
            if (thread != null) return false;

            Logger.Debug("Enabling WinAPI input hooks");

            inputSuccessful = false;
            thread          = new Thread(Loop);

            try {
                thread.Start();
            } catch (Exception ex) {
                Logger.Error(ex, "Failed to start WinAPI input hook thread.");
                thread = null;
                return false;
            }

            // Wait for the hook to be completed and return the status
            inputHookEvent.WaitOne();

            if (!inputSuccessful) {
                // Ensure the failed hook thread is cleaned up so a later focus
                // event can retry enabling the hooks.
                stopRequested = true;
                thread.Join();
                stopRequested = false;
                thread        = null;
                return false;
            }

            return true;
        }

        public void DisableHook() {
            if ((thread == null) || stopRequested) return;

            Logger.Debug("Disabling WinAPI input hooks");

            mouseHookManager.DisableHook();
            keyboardHookManager.DisableHook();

            stopRequested = true;
            thread.Join();

            stopRequested = false;
            thread        = null;
        }

        public void RegisterMouseHandler(HandleMouseInputDelegate handleMouseInputCallback) { mouseHookManager.RegisterHandler(handleMouseInputCallback); }

        public void UnregisterMouseHandler(HandleMouseInputDelegate handleMouseInputCallback) { mouseHookManager.UnregisterHandler(handleMouseInputCallback); }

        public void RegisterKeyboardHandler(HandleKeyboardInputDelegate handleKeyboardInputCallback) { keyboardHookManager.RegisterHandler(handleKeyboardInputCallback); }

        public void UnregisterKeyboardHandler(HandleKeyboardInputDelegate handleKeyboardInputCallback) { keyboardHookManager.UnregisterHandler(handleKeyboardInputCallback); }

        private void Loop() {
            using Timer timer = new Timer {
                Interval = 10
            };

            timer.Tick += (sender, e) => {
                if (stopRequested) {
                    Logger.Debug("Stopping message loop");
                    Application.ExitThread();
                }
            };

            bool hooksEnabled = false;

            try {
                bool mouseEnabled    = mouseHookManager.EnableHook();
                bool keyboardEnabled = mouseEnabled && keyboardHookManager.EnableHook();

                hooksEnabled = mouseEnabled && keyboardEnabled;

                if (!hooksEnabled) {
                    // Avoid leaving a partially enabled hook behind.
                    mouseHookManager.DisableHook();
                    keyboardHookManager.DisableHook();
                }
            } catch (Exception ex) {
                Logger.Error(ex, "Failed to enable WinAPI input hooks.");
                mouseHookManager.DisableHook();
                keyboardHookManager.DisableHook();
            } finally {
                inputSuccessful = hooksEnabled;
                inputHookEvent.Set();
            }

            if (!hooksEnabled) {
                Logger.Debug("Message loop not started because WinAPI input hooks failed to enable.");
                return;
            }

            timer.Start();

            Logger.Debug("Starting message loop");

            // Start the message loop
            Application.Run();
            Logger.Debug("Message loop stopped");
        }

        #region IDisposable Support

        private bool isDisposed = false;

        protected virtual void Dispose(bool isDisposing) {
            if (!isDisposed) {
                if (isDisposing) {
                    inputHookEvent.Dispose();
                    Unload();
                }

                isDisposed = true;
            }
        }

        public void Dispose() { Dispose(true); }

        #endregion

    }

}
