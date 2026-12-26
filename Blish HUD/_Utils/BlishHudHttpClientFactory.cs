using System.Net.Http;
using Flurl.Http.Configuration;

namespace Blish_HUD {

    /// <summary>
    /// Central HTTP client factory used by all Flurl HTTP requests.
    /// </summary>
    /// <remarks>
    /// All downloads (module repo, packages, asset cache, spoiled list, update checks, etc.)
    /// go through Flurl and therefore through this factory.  When moving to .NET 10, this is
    /// the single place where the connection handler should be swapped for a
    /// <c>SocketsHttpHandler</c> using the Happy Eyeballs connection callback.
    /// </remarks>
    internal sealed class BlishHudHttpClientFactory : DefaultHttpClientFactory {

        public override HttpMessageHandler CreateMessageHandler() {
            // On .NET Framework use Flurl's default handler.  On .NET 10, return a
            // SocketsHttpHandler here (with the same AutomaticDecompression settings and
            // the Happy Eyeballs ConnectCallback) so every Flurl request uses it.
            return base.CreateMessageHandler();
        }

    }

}
