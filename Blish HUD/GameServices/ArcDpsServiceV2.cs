using Blish_HUD.GameServices.ArcDps;
using Blish_HUD.GameServices.ArcDps.V2;
using Blish_HUD.GameServices.ArcDps.V2.Models;
using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Blish_HUD {

    public class ArcDpsServiceV2 : GameService {
        private static readonly Logger Logger = Logger.GetLogger<ArcDpsServiceV2>();

        /// <summary>
        /// The timespan after which ArcDPS is treated as not responding.
        /// </summary>
        private readonly TimeSpan _leeway = TimeSpan.FromMilliseconds(1000);
        private readonly CancellationTokenSource _arcDpsClientCancellationTokenSource = new CancellationTokenSource();
        private readonly List<Action> _registerListeners = new List<Action>();
        private IArcDpsClient _arcDpsClient;
        private bool _hudIsActive;
        private Stopwatch _stopwatch;
        private bool _subscribed;

#if DEBUG
        public static long Counter => ArcDpsClient.Counter;
#endif

        /// <summary>
        ///     Triggered upon error of the underlaying socket listener.
        /// </summary>
        public event EventHandler<SocketError> Error;

        /// <summary>
        ///     Provides common fields that multiple modules might want to track
        /// </summary>
        public CommonFields Common { get; private set; }

        /// <summary>
        ///     Indicates if arcdps updated <see cref="HudIsActive" /> in the last second (it should every in-game frame)
        /// </summary>
        public bool RenderPresent { get; private set; }

        /// <summary>
        ///     Indicates if the socket listener for the arcdps service is running and arcdps sent an update in the last second.
        /// </summary>
        public bool Running => (this._arcDpsClient?.Client?.Connected ?? false) && this.RenderPresent;

        /// <summary>
        ///     Indicates if arcdps currently draws its HUD (not in character select, cut scenes or loading screens)
        /// </summary>
        public bool HudIsActive {
            get {
                lock (_stopwatch) {
                    return _hudIsActive;
                }
            }
            private set {
                lock (_stopwatch) {
                    _stopwatch.Restart();
                    _hudIsActive = value;
                }
            }
        }

        public bool IsMessageTypeAvailable(MessageType type)
            => _arcDpsClient.IsMessageTypeAvailable(type);

        public void RegisterMessageType<T>(IArcDpsMessageListener<T> listener)
            where T : struct {
            Action action = () => _arcDpsClient.RegisterMessageTypeListener(listener);
            _registerListeners.Add(action);
            if (_arcDpsClient != null) {
                action();
            }
        }

        [Obsolete("Use RegisterMessageType<T>(IArcDpsMessageListener<T> listener) instead")]
        public void RegisterMessageType<T>(MessageType messageType, Func<T, CancellationToken, Task> listener)
            where T : struct {
            RegisterMessageType(new ArcDpsMessageListener<T>(messageType, listener));
        }

        [Obsolete("Use RegisterMessageType<T>(IArcDpsMessageListener<T> listener) instead")]
        public void RegisterMessageType<T>(int messageType, Func<T, CancellationToken, Task> listener) 
            where T : struct {
            RegisterMessageType(new ArcDpsMessageListener<T>((MessageType)messageType, listener));
        }

        protected override void Initialize() {
            this.Common = new CommonFields();
            _stopwatch = new Stopwatch();
        }

        protected override void Load() {
            Gw2Mumble.Info.ProcessIdChanged += Start;
            _stopwatch.Start();
        }

        /// <summary>
        /// Starts the socket listener for the arc dps bridge.
        /// </summary>
        private void Start(object sender, ValueEventArgs<uint> value) {
            this.Start(value.Value);
        }

        /// <summary>
        /// Starts the socket listener for the arc dps bridge.
        /// </summary>
        private void Start(uint processId) {
            if (this.Loaded) {
                var version = GetVersion(processId);
                if (version == ArcDpsBridgeVersion.None) {
                    return;
                }

                if (_arcDpsClient != null) {
                    _arcDpsClient.Error -= SocketErrorHandler;
                    _arcDpsClientCancellationTokenSource.Cancel();
                    _arcDpsClient.Dispose();
                    _arcDpsClient = null;
                }

                _arcDpsClient = new ArcDpsClient(version);

                foreach (var item in _registerListeners) {
                    item();
                }

                _arcDpsClient.Error += SocketErrorHandler;
                _arcDpsClient.Initialize(new IPEndPoint(IPAddress.Loopback, GetPort(processId, version)), _arcDpsClientCancellationTokenSource.Token);

                RegisterMessageType(new ArcDpsMessageListener<ImGuiCallback>(MessageType.ImGui, async (imGuiCallback, ct) => {
                    this.HudIsActive = imGuiCallback.NotCharacterSelectOrLoading != 0;
                }));
            }
        }

        private static int GetPort(uint processId, ArcDpsBridgeVersion version) {
            ushort pid;

            unchecked {
                pid = (ushort)processId;
            }

            // +1 for V2 and +0 for V1
            var port = pid | (1 << 14) | (1 << 15);
            if (version == ArcDpsBridgeVersion.V2) {
                port++;
            }

            return port;
        }

        protected override void Unload() {
            Gw2Mumble.Info.ProcessIdChanged -= Start;
            _arcDpsClientCancellationTokenSource?.Cancel();
            _arcDpsClientCancellationTokenSource?.Dispose();
            _stopwatch?.Stop();

            if (_arcDpsClient != null) {
                _arcDpsClient.Error -= SocketErrorHandler;
                _arcDpsClient.Disconnect();
                _arcDpsClient.Dispose();
                _arcDpsClient = null;
            }

            this.RenderPresent = false;
        }

        protected override void Update(GameTime gameTime) {
            TimeSpan elapsed;

            lock (_stopwatch) {
                elapsed = _stopwatch.Elapsed;
            }

            this.RenderPresent = elapsed < _leeway;
        }

        private void SocketErrorHandler(object sender, SocketError socketError) {
            // Socketlistener stops by itself.
            Logger.Error("Encountered socket error: {0}", socketError.ToString());

            this.Error?.Invoke(this, socketError);
        }

        private ArcDpsBridgeVersion GetVersion(uint processId) {
            int v2Port = GetPort(processId, ArcDpsBridgeVersion.V2);
            int v1Port = GetPort(processId, ArcDpsBridgeVersion.V1);

            IPEndPoint[] listeners;

            try {
                listeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
            } catch (NetworkInformationException ex) {
                Logger.Warn(ex, "Failed to enumerate TCP listeners.  Assuming arcdps-bhud is not running.");
                return ArcDpsBridgeVersion.None;
            }

            bool v1Listening = false;

            foreach (var listener in listeners) {
                if (listener.Port == v2Port) {
                    return ArcDpsBridgeVersion.V2;
                }

                v1Listening |= listener.Port == v1Port;
            }

            return v1Listening ? ArcDpsBridgeVersion.V1 : ArcDpsBridgeVersion.None;
        }
    }

}