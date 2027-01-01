using System.Collections;
using Blish_HUD.DebugHelper.Models;
using Blish_HUD.DebugHelper.Services;

namespace Blish_HUD.Input {

    internal class DebugHelperMouseHookManager : DebugHelperInputHookManager<HandleMouseInputDelegate, MouseEventMessage>, IMouseHookManager {

        public DebugHelperMouseHookManager(IMessageService debugHelperMessageService) : base(debugHelperMessageService) { }

        protected override void HookCallback(MouseEventMessage message) {
            MouseEventType eventType = MouseInputDecoder.DecodeEventType(message.EventType, message.MouseData);
            MouseEventArgs mouseEventArgs = new MouseEventArgs(
                                                               eventType, message.PointX, message.PointY, message.MouseData, message.Flags,
                                                               message.Time, message.ExtraInfo
                                                              );

            bool isHandled = false;

            lock (((IList) this.Handlers).SyncRoot) {
                foreach (HandleMouseInputDelegate handler in this.Handlers) {
                    isHandled = handler(mouseEventArgs);
                    if (isHandled) break;
                }
            }

            MouseResponseMessage response = new MouseResponseMessage {
                Id        = message.Id,
                IsHandled = isHandled
            };

            this.DebugHelperMessageService.Send(response);
        }

        protected override void DummyHookCallback(MouseEventMessage message) {
            MouseResponseMessage response = new MouseResponseMessage {
                Id        = message.Id,
                IsHandled = false
            };

            this.DebugHelperMessageService.Send(response);
        }

    }

}
