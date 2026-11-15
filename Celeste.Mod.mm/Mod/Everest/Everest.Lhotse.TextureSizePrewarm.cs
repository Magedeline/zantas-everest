using Microsoft.Xna.Framework.Graphics;
using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace Celeste.Mod {
    public static partial class Everest {
        public static partial class Lhotse {

            /// <summary>
            /// Reads the PNG headers of all mod atlas textures in parallel right before the atlases are
            /// built, so creating each texture doesn't have to open its file on the main thread just to
            /// learn its size. Nothing is persisted: sizes are read during this startup and dropped once
            /// loading is done, so there is no cache that could go stale.
            /// </summary>
            internal static class TextureSizePrewarm {

                private static ConcurrentDictionary<ModAsset, (int Width, int Height)> sizes;

                // Every asset path ending in ".meta" known when loading started. While set, textures without a
                // matching entry skip the .meta lookup, which otherwise makes every decode thread queue on the
                // global content map lock. Read-only after creation, so safe to read from many threads.
                private static HashSet<string> metaPaths;

                /// <summary>
                /// False only when it is certain that no .meta asset exists for the given virtual path.
                /// </summary>
                internal static bool MayHaveMeta(string pathVirtual) {
                    HashSet<string> current = metaPaths;
                    return current == null || current.Contains(pathVirtual + ".meta");
                }

                internal static void Run() {
                    Stopwatch watch = Stopwatch.StartNew();

                    HashSet<string> metas = new HashSet<string>();
                    lock (Content.Map) {
                        foreach (string key in Content.Map.Keys)
                            if (key.EndsWith(".meta", StringComparison.Ordinal))
                                metas.Add(key);
                    }
                    metaPaths = metas;

                    List<ModAsset> assets = new List<ModAsset>();
                    lock (Content.Mods) {
                        foreach (ModContent mod in Content.Mods)
                            foreach (ModAsset asset in mod.List)
                                if (asset.Type == typeof(Texture2D) && asset.Format == "png" &&
                                    asset.PathVirtual.StartsWith("Graphics/Atlases/", StringComparison.Ordinal))
                                    assets.Add(asset);
                    }

                    ConcurrentDictionary<ModAsset, (int, int)> result = new ConcurrentDictionary<ModAsset, (int, int)>();
                    Parallel.ForEach(assets, asset => {
                        try {
                            if (!asset.StreamAsync)
                                return;
                            using Stream stream = asset.Stream;
                            if (stream != null && TryReadPNGSize(stream, out int w, out int h))
                                result[asset] = (w, h);
                        } catch {
                            // Leave it to the regular preload path, which reports the problem properly.
                        }
                    });

                    sizes = result;
                    Logger.Info("lhotse", $"Prewarmed {result.Count} of {assets.Count} mod texture sizes in {watch.ElapsedMilliseconds}ms");
                }

                internal static bool TryTake(ModAsset asset, out int width, out int height) {
                    ConcurrentDictionary<ModAsset, (int Width, int Height)> current = sizes;
                    if (current != null && asset != null && current.TryRemove(asset, out (int Width, int Height) size)) {
                        width = size.Width;
                        height = size.Height;
                        return true;
                    }
                    width = height = 0;
                    return false;
                }

                internal static void Clear() {
                    sizes = null;
                    metaPaths = null;
                }

                // Same checks as VirtualTexture.PreloadSizeFromPNG; anything unexpected is left to that path.
                private static bool TryReadPNGSize(Stream stream, out int width, out int height) {
                    width = height = 0;
                    Span<byte> header = stackalloc byte[24];
                    int read = 0;
                    while (read < header.Length) {
                        int n = stream.Read(header[read..]);
                        if (n <= 0)
                            return false;
                        read += n;
                    }
                    if (BinaryPrimitives.ReadUInt64LittleEndian(header) != 0x0A1A0A0D474E5089UL ||
                        BinaryPrimitives.ReadUInt32LittleEndian(header[8..]) != 0x0D000000U ||
                        BinaryPrimitives.ReadUInt32LittleEndian(header[12..]) != 0x52444849U)
                        return false;
                    width = BinaryPrimitives.ReadInt32BigEndian(header[16..]);
                    height = BinaryPrimitives.ReadInt32BigEndian(header[20..]);
                    return true;
                }

            }

        }
    }
}
