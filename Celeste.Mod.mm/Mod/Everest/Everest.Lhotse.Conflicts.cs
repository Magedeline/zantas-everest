using MonoMod.Utils;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;

namespace Celeste.Mod {
    public static partial class Everest {
        public static partial class Lhotse {

            /// <summary>
            /// Keeps track of which mods hook which methods, to report methods shared by several mods
            /// and to point at the mods most likely involved in a crash. Observational only.
            /// </summary>
            public static class Conflicts {

                private sealed class HookRecord {
                    public object Detour;
                    public string Mod;
                    public string Kind;
                    public MethodBase Entry;
                }

                private static readonly Dictionary<MethodBase, List<HookRecord>> byMethod = new Dictionary<MethodBase, List<HookRecord>>();
                private static readonly Dictionary<object, MethodBase> byDetour = new Dictionary<object, MethodBase>();
                private static readonly Dictionary<string, MethodBase> byId = new Dictionary<string, MethodBase>();
                // The mod's own hook method -> the method it hooks. A detoured method never shows up on a
                // stack itself, but the hook method does, so this is how a crash is tied back to its target.
                private static readonly Dictionary<MethodBase, MethodBase> byEntry = new Dictionary<MethodBase, MethodBase>();

                /// <summary>
                /// The name of the mod an assembly belongs to, or null if it isn't a mod assembly.
                /// </summary>
                public static string GetModName(Assembly asm) {
                    if (asm == null)
                        return null;
                    return (AssemblyLoadContext.GetLoadContext(asm) as EverestModuleAssemblyContext)?.ModuleMeta?.Name;
                }

                internal static void Record(Assembly owner, MethodBase target, string kind, object detour, MethodBase entry) {
                    if (owner == null || target == null || detour == null)
                        return;
                    // The hook method's own assembly is the most reliable owner; the stack-walked owner can be
                    // a system assembly when the hook was applied through reflection or a delegate.
                    string mod = GetModName(entry?.DeclaringType?.Assembly) ?? GetModName(owner) ?? owner.GetName().Name;
                    lock (byMethod) {
                        if (!byMethod.TryGetValue(target, out List<HookRecord> hooks)) {
                            byMethod[target] = hooks = new List<HookRecord>();
                            try {
                                byId[target.GetID()] = target;
                            } catch {
                                // The ID is only used to match dynamic stack frames; do without it.
                            }
                        }
                        hooks.Add(new HookRecord { Detour = detour, Mod = mod, Kind = kind, Entry = entry });
                        byDetour[detour] = target;
                        if (entry != null)
                            byEntry[entry] = target;
                    }
                }

                internal static void Remove(object detour) {
                    if (detour == null)
                        return;
                    lock (byMethod) {
                        if (!byDetour.Remove(detour, out MethodBase target))
                            return;
                        if (byMethod.TryGetValue(target, out List<HookRecord> hooks)) {
                            foreach (HookRecord hook in hooks)
                                if (ReferenceEquals(hook.Detour, detour) && hook.Entry != null)
                                    byEntry.Remove(hook.Entry);
                            hooks.RemoveAll(h => ReferenceEquals(h.Detour, detour));
                            if (hooks.Count == 0)
                                byMethod.Remove(target);
                        }
                    }
                }

                private static string Describe(MethodBase method) {
                    string type = method.DeclaringType?.FullName;
                    return type != null ? $"{type}.{method.Name}" : method.Name;
                }

                // "IL: ModA, ModB; On: ModC" - IL edits first, as they change the method body itself.
                private static string DescribeHooks(List<HookRecord> hooks) {
                    return string.Join("; ", hooks
                        .GroupBy(h => h.Kind)
                        .OrderBy(g => g.Key == "IL" ? 0 : 1)
                        .Select(g => $"{g.Key}: {string.Join(", ", g.Select(h => h.Mod).Distinct().OrderBy(m => m, StringComparer.OrdinalIgnoreCase))}"));
                }

                /// <summary>
                /// Number of methods currently hooked by two or more different mods.
                /// </summary>
                public static int SharedMethodCount {
                    get {
                        lock (byMethod)
                            return byMethod.Values.Count(hooks => hooks.Select(h => h.Mod).Distinct().Count() >= 2);
                    }
                }

                /// <summary>
                /// One line per method hooked by two or more different mods, most-shared first.
                /// </summary>
                public static List<string> GetSharedMethodSummaries(int top = int.MaxValue) {
                    lock (byMethod) {
                        return byMethod
                            .Select(kv => (Method: kv.Key, Hooks: kv.Value, Mods: kv.Value.Select(h => h.Mod).Distinct().Count()))
                            .Where(e => e.Mods >= 2)
                            .OrderByDescending(e => e.Mods)
                            .ThenBy(e => Describe(e.Method), StringComparer.Ordinal)
                            .Take(top)
                            .Select(e => $"{e.Mods} mods  {Describe(e.Method)}  [{DescribeHooks(e.Hooks)}]")
                            .ToList();
                    }
                }

                /// <summary>
                /// The mods currently hooking the given method.
                /// </summary>
                public static List<string> GetModsHooking(MethodBase method) {
                    lock (byMethod) {
                        if (method != null && byMethod.TryGetValue(method, out List<HookRecord> hooks))
                            return hooks.Select(h => h.Mod).Distinct().ToList();
                        return new List<string>();
                    }
                }

                // Finds the hooked method a stack frame belongs to, if any.
                private static bool TryGetHooked(MethodBase frameMethod, out MethodBase target, out List<HookRecord> hooks) {
                    target = null;
                    hooks = null;
                    if (frameMethod == null)
                        return false;

                    if (byMethod.TryGetValue(frameMethod, out hooks)) {
                        target = frameMethod;
                        return true;
                    }

                    // A mod's hook method: report the method it hooks.
                    if (byEntry.TryGetValue(frameMethod, out target) && byMethod.TryGetValue(target, out hooks))
                        return true;

                    // Hooked methods run as generated methods whose name wraps the original method's ID in angle brackets.
                    if (frameMethod.DeclaringType == null) {
                        string name = frameMethod.Name;
                        int start = name.IndexOf((char) 60);
                        int end = name.LastIndexOf((char) 62);
                        if (start >= 0 && end > start + 1 &&
                            byId.TryGetValue(name.Substring(start + 1, end - start - 1), out target) &&
                            byMethod.TryGetValue(target, out hooks))
                            return true;
                    }

                    target = null;
                    hooks = null;
                    return false;
                }

                /// <summary>
                /// Describes which mods are on an exception's stack and which mods hook the game methods on it.
                /// This narrows down where to look; it does not prove which mod is at fault.
                /// </summary>
                public static string Analyze(Exception error) {
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine("Lhotse crash analysis (where to look first, not proof of fault)");
                    if (error == null) {
                        sb.Append(" - no exception given");
                        return sb.ToString();
                    }

                    // Innermost exception first: that is where things actually went wrong.
                    List<Exception> chain = new List<Exception>();
                    for (Exception e = error; e != null && chain.Count < 16; e = e.InnerException)
                        chain.Add(e);
                    chain.Reverse();

                    List<string> direct = new List<string>();
                    List<string> directDetail = new List<string>();
                    List<string> hooked = new List<string>();
                    List<string> hookedMods = new List<string>();
                    HashSet<MethodBase> seenTargets = new HashSet<MethodBase>();

                    lock (byMethod) {
                        foreach (Exception e in chain) {
                            StackFrame[] frames = new StackTrace(e, false).GetFrames() ?? Array.Empty<StackFrame>();
                            foreach (StackFrame frame in frames) {
                                MethodBase method = frame.GetMethod();
                                if (method == null)
                                    continue;

                                string mod = GetModName(method.DeclaringType?.Assembly);
                                if (mod != null && !direct.Contains(mod)) {
                                    direct.Add(mod);
                                    directDetail.Add($"{mod} (in {Describe(method)})");
                                }

                                if (TryGetHooked(method, out MethodBase target, out List<HookRecord> hooks) && seenTargets.Add(target)) {
                                    hooked.Add($"{Describe(target)}  [{DescribeHooks(hooks)}]");
                                    foreach (string hookMod in hooks.OrderBy(h => h.Kind == "IL" ? 0 : 1).Select(h => h.Mod))
                                        if (!hookedMods.Contains(hookMod))
                                            hookedMods.Add(hookMod);
                                }
                            }
                        }
                    }

                    if (direct.Count > 0) {
                        sb.AppendLine(" Mods with their own code on the crash stack, closest to the crash first:");
                        foreach (string line in directDetail)
                            sb.AppendLine($"  - {line}");
                    } else {
                        sb.AppendLine(" No mod code is directly on the crash stack.");
                    }

                    if (hooked.Count > 0) {
                        sb.AppendLine(" Hooked methods on the crash stack and the mods hooking them:");
                        foreach (string line in hooked)
                            sb.AppendLine($"  - {line}");
                    } else {
                        sb.AppendLine(" No hooked methods are on the crash stack.");
                    }

                    List<string> suspects = direct.Concat(hookedMods.Where(m => !direct.Contains(m))).Take(5).ToList();
                    sb.Append(suspects.Count > 0
                        ? $" Look first at: {string.Join(", ", suspects)}"
                        : " No mod stands out from the stack; this may be a vanilla or loader problem.");
                    return sb.ToString();
                }

                /// <summary>
                /// Write a short summary of shared hooks to the log.
                /// </summary>
                public static void LogReport(int top = 10) {
                    List<string> shared = GetSharedMethodSummaries(top);
                    int total = SharedMethodCount;
                    if (total == 0)
                        return;
                    Logger.Info("lhotse", $"{total} methods are hooked by two or more mods. Most shared:\n  " + string.Join("\n  ", shared));
                }

            }

        }
    }
}
