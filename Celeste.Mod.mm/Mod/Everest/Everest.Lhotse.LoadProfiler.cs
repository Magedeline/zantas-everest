using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;

namespace Celeste.Mod {
    public static partial class Everest {
        public static partial class Lhotse {

            /// <summary>
            /// Records how long each mod spends in each stage of loading.
            /// Purely observational: it never changes load order or behaviour.
            /// </summary>
            public static class LoadProfiler {

                public enum Phase {
                    /// <summary>Scanning the mod's zip / folder / assembly for assets.</summary>
                    Crawl,
                    /// <summary>Loading (and if needed relinking) the mod's DLL.</summary>
                    Assembly,
                    /// <summary>EverestModule.LoadSettings + Load (where most mods apply their hooks).</summary>
                    Load,
                    /// <summary>EverestModule.LoadContent.</summary>
                    LoadContent,
                    /// <summary>EverestModule.Initialize.</summary>
                    Initialize
                }

                private static readonly int PhaseCount = Enum.GetValues<Phase>().Length;

                public sealed class Entry {
                    public string Name { get; }
                    private readonly long[] ticks = new long[PhaseCount];

                    internal Entry(string name) {
                        Name = name;
                    }

                    internal void Add(Phase phase, long elapsed) => ticks[(int) phase] += elapsed;

                    /// <summary>Time spent in the given phase, in milliseconds.</summary>
                    public double GetMs(Phase phase) => ticks[(int) phase] * 1000.0 / Stopwatch.Frequency;

                    /// <summary>Time spent across all phases, in milliseconds.</summary>
                    public double TotalMs => ticks.Sum() * 1000.0 / Stopwatch.Frequency;
                }

                private static readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>();

                /// <summary>
                /// Snapshot of all recorded mods, slowest first.
                /// </summary>
                public static List<Entry> GetEntries() {
                    lock (entries)
                        return entries.Values.OrderByDescending(e => e.TotalMs).ToList();
                }

                /// <summary>
                /// Time everything until the returned scope is disposed and add it to the given mod and phase.
                /// </summary>
                public static Scope Measure(string modName, Phase phase) => new Scope(modName, phase);

                internal static Scope Measure(EverestModule module, Phase phase)
                    => new Scope(module?.Metadata?.Name ?? module?.GetType().FullName, phase);

                public readonly struct Scope : IDisposable {
                    private readonly string name;
                    private readonly Phase phase;
                    private readonly long start;

                    internal Scope(string name, Phase phase) {
                        this.name = name;
                        this.phase = phase;
                        start = Stopwatch.GetTimestamp();
                    }

                    public void Dispose() {
                        if (string.IsNullOrEmpty(name))
                            return;
                        long elapsed = Stopwatch.GetTimestamp() - start;
                        lock (entries) {
                            if (!entries.TryGetValue(name, out Entry entry))
                                entries[name] = entry = new Entry(name);
                            entry.Add(phase, elapsed);
                        }
                    }
                }

                /// <summary>
                /// Write the slowest mods to the log.
                /// </summary>
                public static void LogReport(int top = 15) {
                    List<Entry> all = GetEntries();
                    if (all.Count == 0)
                        return;

                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine($"Mod load times: {all.Sum(e => e.TotalMs):F0}ms measured across {all.Count} mods. Slowest {Math.Min(top, all.Count)}:");
                    sb.AppendLine($"  {"total",8} {"crawl",8} {"dll",8} {"load",8} {"content",8} {"init",8}  mod");
                    foreach (Entry e in all.Take(top))
                        sb.AppendLine($"  {e.TotalMs,6:F0}ms {e.GetMs(Phase.Crawl),6:F0}ms {e.GetMs(Phase.Assembly),6:F0}ms {e.GetMs(Phase.Load),6:F0}ms {e.GetMs(Phase.LoadContent),6:F0}ms {e.GetMs(Phase.Initialize),6:F0}ms  {e.Name}");
                    Logger.Info("lhotse", sb.ToString().TrimEnd());
                }

            }

        }
    }
}
