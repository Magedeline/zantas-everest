using Monocle;
using System;
using System.Diagnostics;

namespace Celeste.Mod {
    public static partial class Everest {
        public static partial class Lhotse {

            /// <summary>
            /// Writes long frames to the log, with how much of the time was garbage collection, so that stutters can be traced.
            /// Purely observational. Loading screens and scene changes are left out.
            /// </summary>
            public static class FrameWatch {

                /// <summary>Frames that take longer than this many milliseconds are logged.</summary>
                public const double ThresholdMs = 50;

                private const double MinSecondsBetweenLogs = 1;

                private static long lastTick, lastLog, lastAllocated;
                private static TimeSpan lastPause;
                private static int lastGen2;
                private static WeakReference<Scene> lastScene;
                private static string lastRoom;
                private static int skipped;

                internal static void Tick() {
                    long now = Stopwatch.GetTimestamp();
                    long allocated = GC.GetTotalAllocatedBytes(false);
                    TimeSpan pause = GC.GetTotalPauseDuration();
                    int gen2 = GC.CollectionCount(2);
                    Scene scene = Engine.Scene;
                    string room = (scene as Level)?.Session?.Level;

                    double ms = (now - lastTick) * 1000.0 / Stopwatch.Frequency;
                    bool sameScene = lastScene != null && lastScene.TryGetTarget(out Scene previous) && previous == scene
                        && scene is not (GameLoader or LevelLoader or OverworldLoader or AssetReloadHelper);
                    if (sameScene && ms > ThresholdMs && Engine.Instance.IsActive) {
                        if ((now - lastLog) / (double) Stopwatch.Frequency < MinSecondsBetweenLogs) {
                            skipped++;
                        } else {
                            string where = scene is Level level ? $"{level.Session.Area.GetSID()} room {lastRoom}{(room != lastRoom ? $" -> {room}" : "")}" : scene.GetType().Name;
                            Logger.Info("lhotse", $"Long frame: {ms:F0} ms in {where} (garbage collection {(pause - lastPause).TotalMilliseconds:F0} ms, "
                                + $"{gen2 - lastGen2} full; {(allocated - lastAllocated) / 1048576.0:F1} MB allocated{(skipped > 0 ? $"; {skipped} more not logged" : "")})");
                            lastLog = now;
                            skipped = 0;
                        }
                    }

                    if (!sameScene)
                        lastScene = scene == null ? null : new WeakReference<Scene>(scene);
                    lastRoom = room;
                    lastTick = now;
                    lastAllocated = allocated;
                    lastPause = pause;
                    lastGen2 = gen2;
                }

            }

        }
    }
}
