using System.Collections.Generic;
using System.Threading;
using Microsoft.Xna.Framework.Input;

namespace Blish_HUD.Input {

    /// <summary>
    /// Thread-safe set of staged keybindings used to block configured inputs from
    /// reaching the game. Queries are non-blocking so the low-level input hooks fail
    /// open rather than delaying user input.
    /// </summary>
    internal class StagedKeyBindings {

        private static readonly Logger Logger = Logger.GetLogger<StagedKeyBindings>();

        private readonly ReaderWriterLockSlim _lock     = new ReaderWriterLockSlim();
        private readonly HashSet<KeyBinding> _bindings = new HashSet<KeyBinding>();

        public void Stage(KeyBinding keyBinding) {
            _lock.EnterWriteLock();
            try {
                if (_bindings.Add(keyBinding)) {
                    Logger.Debug("Staging keybind {keybind}.", keyBinding.GetBindingDisplayText());
                }
            } finally {
                _lock.ExitWriteLock();
            }
        }

        public void Unstage(KeyBinding keyBinding) {
            _lock.EnterWriteLock();
            try {
                if (_bindings.Remove(keyBinding)) {
                    Logger.Debug("Unstaging keybind {keybind}.", keyBinding.GetBindingDisplayText());
                }
            } finally {
                _lock.ExitWriteLock();
            }
        }

        public bool ContainsKey(Keys key) {
            if (!_lock.TryEnterReadLock(0)) return false;

            try {
                foreach (var keyBinding in _bindings) {
                    if (keyBinding.PrimaryKey == key) {
                        return true;
                    }
                }

                return false;
            } finally {
                _lock.ExitReadLock();
            }
        }

        public bool ContainsMouseButton(MouseButton mouseButton) {
            if (!_lock.TryEnterReadLock(0)) return false;

            try {
                foreach (var keyBinding in _bindings) {
                    if (keyBinding.MouseButton == mouseButton) {
                        return true;
                    }
                }

                return false;
            } finally {
                _lock.ExitReadLock();
            }
        }

    }

}
