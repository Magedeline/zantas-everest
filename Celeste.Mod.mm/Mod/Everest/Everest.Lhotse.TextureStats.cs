using System.Diagnostics;
using System.Threading;

namespace Celeste.Mod {
    public static partial class Everest {
        public static partial class Lhotse {

            /// <summary>
            /// Totals for mod texture loading, summed across all threads. Observational only.
            /// </summary>
            public static class TextureStats {
                internal static long PreloadTicks, DecodeTicks, UploadTicks;
                internal static int PreloadCount, DecodeCount, UploadCount;
                internal static long Pixels;
                internal static long OpenTicks, MetaTicks;
                internal static int PeakThreads;

                internal static void AddOpenAndMeta(long start, long opened) {
                    long now = Stopwatch.GetTimestamp();
                    Interlocked.Add(ref OpenTicks, opened - start);
                    Interlocked.Add(ref MetaTicks, now - opened);
                    int threads = System.Threading.ThreadPool.ThreadCount;
                    if (threads > PeakThreads)
                        PeakThreads = threads;
                }

                public static double PreloadMs => PreloadTicks * 1000.0 / Stopwatch.Frequency;
                public static double DecodeMs => DecodeTicks * 1000.0 / Stopwatch.Frequency;
                public static double UploadMs => UploadTicks * 1000.0 / Stopwatch.Frequency;

                internal static void AddPreload(long start) {
                    Interlocked.Add(ref PreloadTicks, Stopwatch.GetTimestamp() - start);
                    Interlocked.Increment(ref PreloadCount);
                }

                internal static void AddDecode(long start, int w, int h) {
                    Interlocked.Add(ref DecodeTicks, Stopwatch.GetTimestamp() - start);
                    Interlocked.Increment(ref DecodeCount);
                    Interlocked.Add(ref Pixels, (long) w * h);
                }

                internal static void AddUpload(long start) {
                    Interlocked.Add(ref UploadTicks, Stopwatch.GetTimestamp() - start);
                    Interlocked.Increment(ref UploadCount);
                }

                public static void LogReport() {
                    Logger.Info("lhotse", $"Mod textures: {DecodeCount} decoded ({Pixels / 1000000.0:F0} MP). " +
                        $"Size preload {PreloadMs:F0}ms over {PreloadCount} files (loader thread), " +
                        $"decode {DecodeMs:F0}ms (summed over worker threads), " +
                        $"GPU upload {UploadMs:F0}ms over {UploadCount} textures (main thread). " +
                        $"Of decode: file open {OpenTicks * 1000.0 / Stopwatch.Frequency:F0}ms, meta lookup {MetaTicks * 1000.0 / Stopwatch.Frequency:F0}ms; " +
                        $"peak pool threads {PeakThreads} on {System.Environment.ProcessorCount} cores.");
                }
            }

        }
    }
}
