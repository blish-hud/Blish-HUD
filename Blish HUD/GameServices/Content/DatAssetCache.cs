using Blish_HUD.GameServices;
using Flurl.Http;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Blish_HUD.Content {

    public class DatAssetCache : ServiceModule<ContentService> {

        private static readonly Logger Logger = Logger.GetLogger<DatAssetCache>();

        private const string ASSETSERV_HOST = "https://assets.gw2dat.com";

        private const string ASSETCACHE_PATH = "assets/";
        private const string METADATA_FILE   = "metadata.gz";

        private const double RETRY_COUNT  = 5;
        private const int    RETRY_DELAY  = 2000;
        private const double RETRY_RELOAD = 5000d;

        private Point[]                           _textureSizes;
        private Dictionary<int, TextureReference> _textureReferences;
        private Texture2D[]                       _transparentTextures;

        private double _retryTokens = RETRY_COUNT;

        private class TextureReference {

            public int SizeReference { get; }

            public WeakReference<AsyncTexture2D> Texture { get; set; }

            public TextureReference(int sizeReference) {
                this.SizeReference = sizeReference;
            }

        }

        private readonly string _assetCachePath;

        internal DatAssetCache(ContentService service) : base(service) {
            _assetCachePath = DirectoryUtil.RegisterDirectory(DirectoryUtil.CachePath, ASSETCACHE_PATH);

            // We must load ASAP
            EarlyLoad();
        }

        private static Stream LoadFallbackMetadataStream() {
            using var datReader = new ZipArchiveReader(ApplicationSettings.Instance.RefPath);

            if (datReader.FileExists(METADATA_FILE)) {
                try {
                    return datReader.GetFileStream(METADATA_FILE);
                } catch (Exception ex) {
                    Logger.Warn(ex, "Failed to load {metadataFile} from the ref.dat.", METADATA_FILE);
                }
            }

            return Stream.Null;
        }

        private async Task<Stream> DownloadMetadata() {
            string metadataCache = Path.Combine(_assetCachePath, METADATA_FILE);

            byte[] rawMetadata;

            try {
                rawMetadata = await $"{ASSETSERV_HOST}/{METADATA_FILE}".GetBytesAsync();
            } catch (Exception ex) {
                Logger.Warn(ex, "Failed to download asset metadata from server.");

                return Stream.Null;
            }

            // Don't cache (or use) anything that doesn't decompress.
            try {
                using var validationStream = new MemoryStream(rawMetadata, false);
                DecompressMetadata(validationStream);
            } catch (Exception ex) {
                Logger.Warn(ex, "Downloaded asset metadata ({byteCount} bytes) is not valid.  Keeping the existing cache.", rawMetadata.Length);

                return Stream.Null;
            }

            try {
                WriteFileAtomically(metadataCache, rawMetadata);
                Logger.Debug("Metadata update successful");
            } catch (Exception ex) {
                Logger.Warn(ex, "Failed to write asset metadata cache to {metadataCache}.", metadataCache);
            }

            // The download itself is valid, so use it for this session even if caching it failed.
            return new MemoryStream(rawMetadata, false);
        }

        private static void WriteFileAtomically(string path, byte[] contents) {
            string tempPath = path + ".tmp";

            try {
                using (var tempStream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None)) {
                    tempStream.Write(contents, 0, contents.Length);
                    tempStream.Flush(true);
                }

                if (File.Exists(path)) {
                    File.Replace(tempPath, path, null);
                } else {
                    File.Move(tempPath, path);
                }
            } finally {
                TryDeleteFile(tempPath);
            }
        }

        private static void TryDeleteFile(string path) {
            try {
                if (File.Exists(path)) {
                    File.Delete(path);
                }
            } catch (Exception ex) {
                Logger.Warn(ex, "Failed to delete {path}.", path);
            }
        }

        private void EarlyLoad() {
            string metadataCache = Path.Combine(_assetCachePath, METADATA_FILE);

            bool loaded = false;

            // Prefer the existing asset metadata cache.  A corrupt cache (e.g. a zero-filled file left behind by
            // an interrupted write) must not prevent startup, so on failure we delete it and fall back to ref.dat.
            if (File.Exists(metadataCache)) {
                try {
                    using Stream localMetadataStream = File.Open(metadataCache, FileMode.Open, FileAccess.Read, FileShare.Read);

                    if (localMetadataStream.Length == 0) {
                        // An empty cache would otherwise be treated as "no metadata" and skip the ref.dat fallback.
                        throw new InvalidDataException("Cached asset metadata is empty.");
                    }

                    ProcessMetadataStream(localMetadataStream);
                    loaded = true;
                    Logger.Debug("Local asset metadata loaded.");
                } catch (Exception ex) {
                    Logger.Warn(ex, "Cached asset metadata at {metadataCache} is unreadable or corrupt.  Deleting it and falling back to ref.dat.", metadataCache);
                    TryDeleteFile(metadataCache);
                }
            }

            if (!loaded) {
                try {
                    using Stream metadataStream = LoadFallbackMetadataStream();
                    ProcessMetadataStream(metadataStream);
                    Logger.Debug("Fallback asset metadata loaded from ref.dat.");
                } catch (Exception ex) {
                    Logger.Warn(ex, "Fallback asset metadata from ref.dat is unreadable or corrupt.");
                }
            }

            // If neither source could be read, initialize empty so that the service still starts.
            // The background refresh below will merge in metadata from the server if it succeeds.
            if (_textureReferences == null) {
                ProcessMetadataStream(Stream.Null);
            }

            // Trigger background update of asset metadata cache
            _ = Task.Run(async () => {
                try {
                    using var webMetadata = await DownloadMetadata().ConfigureAwait(false);
                    ProcessMetadataStream(webMetadata);
                } catch (Exception ex) {
                    Logger.Warn(ex, "Background asset metadata refresh from server failed.");
                }
            });
        }

        private void ProcessMetadataStream(Stream metadataStream) {
            if (metadataStream.Length == 0) {
                if (_textureReferences == null) {
                    Logger.Warn("Failed to load asset metadata. Textures won't be loaded.");

                    _textureReferences   = new Dictionary<int, TextureReference>(0);
                    _textureSizes        = Array.Empty<Point>();
                    _transparentTextures = Array.Empty<Texture2D>();
                }

                return;
            }

            byte[] data = DecompressMetadata(metadataStream);

            int offset = 0;

            int totalTextureCount = BitConverter.ToInt32(data, offset);
            offset += 4;

            int sizeCount = BitConverter.ToInt32(data, offset);
            offset += 4;

            // Only the very first load (from EarlyLoad on the main thread) initializes.  Anything after that
            // merges, even if the first load came back empty, so that InitializeMetadata never runs off the main thread.
            bool isUpdate = _textureReferences != null;

            if (!isUpdate) {
                InitializeMetadata(data, offset, totalTextureCount, sizeCount);
            } else {
                MergeMetadata(data, offset, totalTextureCount, sizeCount);
            }
        }

        private static byte[] DecompressMetadata(Stream metadataStream) {
            byte[] data;

            using (var gzipStream = new GZipStream(metadataStream, CompressionMode.Decompress, leaveOpen: true))
            using (var ms = new MemoryStream()) {
                gzipStream.CopyTo(ms);
                data = ms.ToArray();
            }

            if (data.Length < 8) {
                throw new InvalidDataException($"Asset metadata payload is too short ({data.Length} bytes).");
            }

            return data;
        }

        private void InitializeMetadata(byte[] data, int offset, int totalTextureCount, int sizeCount) {
            if (totalTextureCount < 0 || sizeCount < 0) {
                throw new InvalidDataException($"Asset metadata header is invalid (textures: {totalTextureCount}, sizes: {sizeCount}).");
            }

            // Initial load — build everything from scratch into locals and only publish once fully parsed,
            // so that a corrupt payload leaves the cache uninitialized (allowing a fallback) rather than half-built.
            var textureReferences   = new Dictionary<int, TextureReference>(Math.Min(totalTextureCount, data.Length / 4));
            var textureSizes        = new Point[sizeCount];
            var transparentTextures = new Texture2D[sizeCount];

            try {
                for (int sizeIndex = 0; sizeIndex < sizeCount; sizeIndex++) {
                    int width = BitConverter.ToInt32(data, offset);
                    offset += 4;
                    int height = BitConverter.ToInt32(data, offset);
                    offset += 4;

                    textureSizes[sizeIndex] = new Point(width, height);
                    transparentTextures[sizeIndex] = new Texture2D(BlishHud.Instance.GraphicsDevice /* This is safe since we're loading early on the main thread */, width, height);
                    transparentTextures[sizeIndex].SetData(new Color[width * height]);

                    int assetCount = BitConverter.ToInt32(data, offset);
                    offset += 4;

                    for (int assetIndex = 0; assetIndex < assetCount; assetIndex++) {
                        textureReferences.Add(BitConverter.ToInt32(data, offset), new TextureReference(sizeIndex));
                        offset += 4;
                    }
                }
            } catch {
                foreach (var texture in transparentTextures) {
                    texture?.Dispose();
                }

                throw;
            }

            _textureSizes        = textureSizes;
            _transparentTextures = transparentTextures;
            _textureReferences   = textureReferences;
        }

        private void MergeMetadata(byte[] data, int offset, int totalTextureCount, int sizeCount) {
            // Merge update — only add new sizes and texture references
            var existingSizes = new Dictionary<Point, int>(_textureSizes.Length);
            for (int i = 0; i < _textureSizes.Length; i++) {
                existingSizes[_textureSizes[i]] = i;
            }

            var textureSizesList = new List<Point>(_textureSizes);
            var transparentTexturesList = new List<Texture2D>(_transparentTextures);

            // Copy existing references into a new dictionary so we can atomically swap later
            var mergedReferences = new Dictionary<int, TextureReference>(Math.Max(totalTextureCount, _textureReferences.Count));
            foreach (var kvp in _textureReferences) {
                mergedReferences[kvp.Key] = kvp.Value;
            }

            int addedCount        = 0;
            int firstNewSizeIndex = textureSizesList.Count;

            // First parse and merge while recording any new sizes
            for (int sizeIndex = 0; sizeIndex < sizeCount; sizeIndex++) {
                int width = BitConverter.ToInt32(data, offset);
                offset += 4;
                int height = BitConverter.ToInt32(data, offset);
                offset += 4;

                var size = new Point(width, height);

                if (!existingSizes.TryGetValue(size, out int resolvedSizeIndex)) {
                    resolvedSizeIndex = textureSizesList.Count;
                    existingSizes[size] = resolvedSizeIndex;
                    textureSizesList.Add(size);
                }

                int assetCount = BitConverter.ToInt32(data, offset);
                offset += 4;

                for (int assetIndex = 0; assetIndex < assetCount; assetIndex++) {
                    int assetId = BitConverter.ToInt32(data, offset);
                    offset += 4;

                    if (!mergedReferences.ContainsKey(assetId)) {
                        mergedReferences[assetId] = new TextureReference(resolvedSizeIndex);
                        addedCount++;
                    }
                }
            }

            int newSizeCount = textureSizesList.Count - firstNewSizeIndex;

            if (newSizeCount > 0) {
                using var ctx = GameService.Graphics.LendGraphicsDeviceContext(true);

                for (int i = firstNewSizeIndex; i < textureSizesList.Count; i++) {
                    var size = textureSizesList[i];

                    var transparentTexture = new Texture2D(ctx.GraphicsDevice, size.X, size.Y);
                    transparentTexture.SetData(new Color[size.X * size.Y]);
                    transparentTexturesList.Add(transparentTexture);
                }
            }

            // Update arrays before the dictionary so that any new size indices
            // are valid before the TextureReferences pointing to them become visible.
            _textureSizes        = textureSizesList.ToArray();
            _transparentTextures = transparentTexturesList.ToArray();
            Volatile.Write(ref _textureReferences, mergedReferences);

            Logger.Debug("Asset metadata merge complete. Added {addedCount} new texture references and {newSizeCount} new sizes ({totalCount} total references).", addedCount, newSizeCount, mergedReferences.Count);
        }

        public override void Load() {
            GameService.Debug.OverlayTexts.Add("LoadedAssetTextures", ReportDebug);
        }

        private double _lastDebugReport = 0;
        private string _lastDebugString = string.Empty;
        private string ReportDebug(GameTime gameTime) {
            // This reporting isn't particularly fast, so we only do it every 2 seconds (only gets called in debug, anyways)
            if (gameTime.TotalGameTime.TotalMilliseconds - _lastDebugReport > 2000) {
                _lastDebugString = null;
                _lastDebugReport = gameTime.TotalGameTime.TotalMilliseconds;
            }

            return _lastDebugString ??= "Loaded Asset Textures: " + _textureReferences.Values.Count(tf => 
                                                                                                          tf.Texture != null 
                                                                                                       && tf.Texture.TryGetTarget(out var texture) 
                                                                                                       && !texture.IsDisposed);
        }

        public override void Update(GameTime gameTime) {
            _retryTokens = Math.Min(_retryTokens + gameTime.ElapsedGameTime.TotalMilliseconds / RETRY_RELOAD, RETRY_COUNT);
        }

        private static async Task<Texture2D> LoadTextureFromFileSystem(string path) {
            if (Program.IsMainThread) {
                await Task.Yield();
            }

            using var sourceStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);

            return TextureUtil.FromStreamPremultiplied(sourceStream);
        }

        private static async Task<Texture2D> LoadTextureFromServ(string path, int assetId) {
            byte[] rawAsset = await $"{ASSETSERV_HOST}/{assetId}.png".GetBytesAsync();

            // Save to local cache for future requests
            using var fileStream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Write, 4096, FileOptions.Asynchronous);
            await fileStream.WriteAsync(rawAsset, 0, rawAsset.Length);

            return TextureUtil.FromStreamPremultiplied(new MemoryStream(rawAsset));
        }

        /// <summary>
        /// Returns the path of a cached asset texture based on its <paramref name="assetId"/>.
        /// The path is returned regardless of if a cached copy of the texture actually exists.
        /// Do not modify the texture at this path.  If you wish to read this file, ensure you
        /// specify <see cref="FileShare.ReadWrite"/> to avoid conflicting with the caching mechanism.
        /// </summary>
        public string GetLocalTexturePath(int assetId) {
            string textureName  = $"{assetId}.png";
            string textureDir   = Path.Combine(_assetCachePath, $"{textureName[0]}");
            string localTexture = Path.Combine(textureDir,      textureName);

            try {
                Directory.CreateDirectory(textureDir);
            } catch (Exception ex) {
                Logger.Warn(ex, "Failed to create directory for texture with path {texturePath}.", localTexture);
            }

            return localTexture;
        }

        /// <summary>
        /// Returns <c>true</c> and assigns the local texture path to
        /// <paramref name="texturePath"/> if the texture has been cached
        /// locally or returns <c>false</c> if no texture is found locally.
        /// </summary>
        public bool TryGetLocalTexturePath(int assetId, out string texturePath) {
            texturePath = GetLocalTexturePath(assetId);

            return File.Exists(texturePath);
        }

        private AsyncTexture2D LoadTexture(int assetId, TextureReference textureReference) {
            var texture = new AsyncTexture2D(_transparentTextures[textureReference.SizeReference]);

            bool locallyCached = TryGetLocalTexturePath(assetId, out string localTexture);

            async void HandleResponse(Task<Texture2D> textureResponse) {
                var loadedTexture = ContentService.Textures.Error;

                if (textureResponse.Exception == null) {
                    loadedTexture = textureResponse.Result;
                } else {
                    Logger.Warn(textureResponse.Exception, "Attempt to read cached texture {localTexture} failed.", localTexture);

                    try {
                        // Clear potentially corrupt textures
                        if (File.Exists(localTexture)) {
                            File.Delete(localTexture);
                        }
                    } catch (Exception ex) {
                        Logger.Warn(ex, "Failed to delete cached texture.");
                    }

                    if (_retryTokens > 1) {
                        _retryTokens--;
                        await Task.Delay(RETRY_DELAY);

                        LoadTextureFromServ(localTexture, assetId).ContinueWith(HandleResponse);
                        return;
                    }
                }

                texture.SwapTexture(loadedTexture);
            }

            if (locallyCached) {
                LoadTextureFromFileSystem(localTexture).ContinueWith(HandleResponse);
            } else {
                LoadTextureFromServ(localTexture, assetId).ContinueWith(HandleResponse);
            }

            return texture;
        }

        /// <summary>
        /// Returns an <see cref="AsyncTexture2D"/> which will swap to the specified asset texture
        /// or <c>null</c> if no such asset texture exists.
        /// </summary>
        public AsyncTexture2D GetTextureFromAssetId(int assetId) {
            if (_textureReferences.TryGetValue(assetId, out var textureReference)) {
                lock (textureReference) {
                    AsyncTexture2D texture = null;

                    if (textureReference.Texture == null) {
                        textureReference.Texture = new WeakReference<AsyncTexture2D>(texture = LoadTexture(assetId, textureReference));
                    } else if (!textureReference.Texture.TryGetTarget(out texture) || texture.Texture.IsDisposed) {
                        textureReference.Texture.SetTarget(texture = LoadTexture(assetId, textureReference));
                    }

                    return texture;
                }
            }

            Logger.Info("Failed to get assetId: " + assetId);

            return null;
        }

        /// <summary>
        /// Returns <c>true</c> and assigns an <see cref="AsyncTexture2D"/> to
        /// <paramref name="texture"/> which will swap to the specified asset texture
        /// or <c>false</c> if no such asset texture exists.
        /// </summary>
        public bool TryGetTextureFromAssetId(int assetId, out AsyncTexture2D texture) {
            texture = GetTextureFromAssetId(assetId);

            return texture != null;
        }

    }
}
