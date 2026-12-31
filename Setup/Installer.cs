using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;

namespace Lhotse.Setup {
    internal enum GameState {
        /// <summary>No Celeste here.</summary>
        NotCeleste,
        /// <summary>Celeste 1.4 or older, with or without Everest.</summary>
        OldCeleste,
        /// <summary>The original Celeste 1.5.</summary>
        Vanilla15,
        /// <summary>Celeste 1.5 with Everest, and a backup of the original.</summary>
        Modded15,
        /// <summary>An installation or removal stopped halfway. The backup is complete, so both can start over.</summary>
        Interrupted15,
        /// <summary>Celeste 1.5, but original files are missing and there is no backup of them.</summary>
        Broken15
    }

    /// <summary>
    /// Installs and removes the fork. The rule everywhere: "orig" is the only copy of the original game, so it is never
    /// changed before the game folder itself is known to be good, and stopping at any point leaves a state that
    /// <see cref="GetState"/> recognizes and that installing or removing again can finish.
    /// </summary>
    internal static class Installer {
        private const string ManifestName = "lhotse-files.txt";
        /// <summary>Exists while the original files are being put back. Whatever the folder looks like, that is not finished then.</summary>
        private const string MarkerName = "lhotse-restoring.txt";

        // Made by MiniInstaller or by the game, so they are not in the package
        private static readonly string[] GeneratedFiles = {
            "MMHOOK_Celeste.dll", "MMHOOK_Celeste.pdb", "Celeste.runtimeconfig.json", "Celeste.deps.json", "Celeste.pdb", "FNA.pdb",
            "BuildIsFNA.txt", "BuildIsXNA.txt", "miniinstaller-log.txt", "everest-launch.txt", "Steamworks.NET.dll"
        };
        private static readonly string[] GeneratedDirs = {
            "lib64-win-x64", "lib64-win-x86", "everest-lib", "EverestSplash", "piton-apphosts", "MiniInstallerWorkspace", "runtimes"
        };
        // MiniInstaller moves these into lib64-win-*, and the original game can't start without them
        private static readonly string[] NativeLibs = { "SDL3.dll", "FNA3D.dll", "fmod.dll", "fmodstudio.dll" };

        public static GameState GetState(string dir) {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                return GameState.NotCeleste;

            string exe = Path.Combine(dir, "Celeste.exe");
            string dll = Path.Combine(dir, "Celeste.dll");
            string orig = Path.Combine(dir, "orig");
            string origDll = Path.Combine(orig, "Celeste.dll");
            bool backup = File.Exists(origDll) && File.Exists(Path.Combine(orig, "Celeste.exe")) && !IsPatched(origDll);

            if (backup && File.Exists(Path.Combine(dir, MarkerName)))
                return GameState.Interrupted15;

            // Celeste 1.4 and older have no Celeste.dll of their own: only Everest makes one there
            if (!File.Exists(dll)) {
                if (backup)
                    return GameState.Interrupted15;
                return File.Exists(exe) ? GameState.OldCeleste : GameState.NotCeleste;
            }

            if (IsPatched(dll)) {
                if (backup)
                    return File.Exists(exe) ? GameState.Modded15 : GameState.Interrupted15;
                return File.Exists(Path.Combine(orig, "Celeste.exe")) && !File.Exists(origDll) ? GameState.OldCeleste : GameState.Broken15;
            }

            bool sameAsBackup = backup && SameContent(dll, origDll);
            bool complete = File.Exists(exe) && NativeLibs.All(lib => File.Exists(Path.Combine(dir, lib)));
            if (sameAsBackup)
                complete &= Directory.GetFiles(orig, "*.dll").All(lib => File.Exists(Path.Combine(dir, Path.GetFileName(lib))));
            if (complete)
                return GameState.Vanilla15;
            // Original code without its libraries: either patching stopped halfway, or the game was updated over Everest.
            // Only in the first case do the libraries in the backup belong to this Celeste.dll.
            return sameAsBackup ? GameState.Interrupted15 : GameState.Broken15;
        }

        /// <summary>What to tell the player about each state.</summary>
        public static string Describe(GameState state) {
            switch (state) {
                case GameState.NotCeleste: return "Choose the folder that has Celeste.exe in it.";
                case GameState.OldCeleste: return "This is Celeste 1.4 or older. Lhotse only works with Celeste 1.5. For this version, use the official Everest: " + Program.OfficialSite;
                case GameState.Vanilla15: return "Celeste 1.5 found. Ready to install.";
                case GameState.Modded15: return "Everest is already installed here. Install updates it.";
                case GameState.Interrupted15: return "An earlier installation or removal was not finished. Press Install or Remove to finish it.";
                default: return "Some original game files are missing. In Steam, choose Properties > Installed Files > Verify integrity of game files, then try again.";
            }
        }

        public static bool CanInstall(GameState state) => state == GameState.Vanilla15 || state == GameState.Modded15 || state == GameState.Interrupted15;
        public static bool CanUninstall(GameState state) => state == GameState.Modded15 || state == GameState.Interrupted15;

        public static void Install(string dir, Action<string> log) {
            using (OnlyOne()) {
                GameState state = GetState(dir);
                if (!CanInstall(state))
                    throw new InvalidOperationException(Describe(state));
                EnsureNotInUse(dir);

                List<string> package = PackageFiles();
                string orig = Path.Combine(dir, "orig");
                string manifest = Path.Combine(dir, ManifestName);
                if (state == GameState.Interrupted15) {
                    log("Finishing what was interrupted: putting the original game files back first...");
                    RestoreOriginals(dir, package);
                } else if (state == GameState.Vanilla15) {
                    if (Directory.Exists(orig) || File.Exists(manifest) || File.Exists(Path.Combine(dir, "Celeste.Mod.mm.dll"))) {
                        // Steam replaced the game's files, or copying stopped halfway, and Everest's files are still here. They must not end up in the backup.
                        RemoveEverestFiles(dir, package);
                        if (Directory.Exists(orig) && !SameContent(Path.Combine(dir, "Celeste.dll"), Path.Combine(orig, "Celeste.dll"))) {
                            // Installing on the backup of an older version would bring that version back
                            string old = orig + "-old-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                            log("The game was updated. The backup of the older version is kept in " + Path.GetFileName(old) + ".");
                            Directory.Move(orig, old);
                        }
                    } else {
                        // A clean game. MiniInstaller backs up its code and libraries; also keep anything else the package replaces.
                        List<string> replaced = package.Where(n => !n.Contains("/")).Concat(GeneratedFiles).Where(n => File.Exists(Path.Combine(dir, n))).ToList();
                        if (replaced.Count > 0) {
                            Directory.CreateDirectory(orig);
                            foreach (string name in replaced)
                                CopyOver(Path.Combine(dir, name), Path.Combine(orig, name));
                        }
                    }
                }

                log("Copying " + package.Count + " files...");
                // Together with the names of an older version, so that those are removed too
                IEnumerable<string> known = File.Exists(manifest) ? File.ReadAllLines(manifest) : new string[0];
                File.WriteAllLines(manifest, known.Concat(package).Distinct(StringComparer.OrdinalIgnoreCase));
                try {
                    ExtractPackage(dir);
                } catch (Exception) {
                    Recover(dir, package);
                    throw;
                }

                log("Patching the game. The first time, this also downloads Microsoft's .NET runtime, so it can take a few minutes...");
                string problem = Patch(dir);
                if (problem != null) {
                    if (Recover(dir, package))
                        problem += Environment.NewLine + "The original game files were put back.";
                    throw new InvalidOperationException(problem);
                }
                log("Done. Start Celeste the way you always do; mods go in the Mods folder.");
            }
        }

        public static void Uninstall(string dir, Action<string> log) {
            using (OnlyOne()) {
                GameState state = GetState(dir);
                if (!CanUninstall(state))
                    throw new InvalidOperationException(state == GameState.Vanilla15 ? "Everest is not installed here." : Describe(state));
                EnsureNotInUse(dir);

                log("Removing Everest's files and putting the original game files back...");
                RestoreOriginals(dir, PackageFiles());
                if (GetState(dir) != GameState.Vanilla15)
                    throw new InvalidOperationException("The original files were copied back, but some are missing. Verify the game's files in Steam. The backup is still in \"orig\".");

                // "orig" holds links to the real Content and Saves folders: remove the links themselves, never what they point to.
                // Renaming comes first, because it fails without changing anything if a program is using the folder.
                string orig = Path.Combine(dir, "orig"), old = orig + "-removing";
                if (Directory.Exists(old))
                    old += "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                Directory.Move(orig, old);
                bool ownSaves = false;
                foreach (string name in new[] { "Content", "Saves" }) {
                    string path = Path.Combine(old, name);
                    if (!Directory.Exists(path))
                        continue;
                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                        Directory.Delete(path, false);
                    else if (name == "Saves")
                        ownSaves = true;
                }
                File.Delete(Path.Combine(dir, ManifestName));
                if (ownSaves)
                    log("The folder \"" + Path.GetFileName(old) + "\" was kept, because it has save files of its own.");
                else
                    DeleteDir(old);
                log("Done. Celeste is back to normal. Your Mods and Saves folders were not touched.");
            }
        }

        /// <summary>After a failed installation: makes the folder the original game again. Returns whether that worked.</summary>
        private static bool Recover(string dir, List<string> package) {
            if (GetState(dir) == GameState.Vanilla15)
                RemoveEverestFiles(dir, package);
            else if (HasBackup(dir))
                RestoreOriginals(dir, package);
            else
                return false;
            File.Delete(Path.Combine(dir, ManifestName));
            return GetState(dir) == GameState.Vanilla15;
        }

        private static bool HasBackup(string dir) {
            string dll = Path.Combine(dir, "orig", "Celeste.dll");
            return File.Exists(dll) && File.Exists(Path.Combine(dir, "orig", "Celeste.exe")) && !IsPatched(dll);
        }

        /// <summary>Removes Everest from the game folder and copies the backup over it. The backup itself is not changed.</summary>
        private static void RestoreOriginals(string dir, List<string> package) {
            string orig = Path.Combine(dir, "orig"), marker = Path.Combine(dir, MarkerName);
            File.WriteAllText(marker, "Lhotse Setup is putting the original game files back. If you see this file, run it again and press Install or Remove.");
            RemoveEverestFiles(dir, package);
            foreach (string name in new[] { "lib", "lib64" })
                if (Directory.Exists(Path.Combine(orig, name)))
                    CopyDir(Path.Combine(orig, name), Path.Combine(dir, name));
            foreach (string file in Directory.GetFiles(orig).Where(f => !f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))) {
                string target = Path.Combine(dir, Path.GetFileName(file));
                CopyOver(file, target);
                if (!SameContent(file, target))
                    throw new IOException("The original " + Path.GetFileName(file) + " could not be put back correctly.");
            }
            File.Delete(marker);
        }

        /// <summary>Removes what the package, an older package or the installation made, but no file the original game has too.</summary>
        private static void RemoveEverestFiles(string dir, List<string> package) {
            HashSet<string> names = new HashSet<string>(GeneratedFiles, StringComparer.OrdinalIgnoreCase);
            names.UnionWith(package.Where(n => !n.Contains("/")));
            string manifest = Path.Combine(dir, ManifestName);
            if (File.Exists(manifest))
                names.UnionWith(File.ReadAllLines(manifest).Where(n => n.Length > 0 && !n.Contains("/")).Select(Path.GetFileName));
            names.ExceptWith(new[] { "Celeste.exe", "Celeste.dll", "FNA.dll", "gamecontrollerdb.txt", "steam_api.dll", "steam_api64.dll" }.Concat(NativeLibs));
            foreach (string name in names) {
                string path = Path.Combine(dir, name);
                if (File.Exists(path) && !File.Exists(Path.Combine(dir, "orig", name)))
                    DeleteFile(path);
            }
            foreach (string name in GeneratedDirs)
                DeleteDir(Path.Combine(dir, name));
        }

        /// <summary>Runs MiniInstaller. Returns what went wrong, or null.</summary>
        private static string Patch(string dir) {
            string exe = Path.Combine(dir, Environment.Is64BitOperatingSystem ? "MiniInstaller-win64.exe" : "MiniInstaller-win.exe");
            ProcessStartInfo start = new ProcessStartInfo(exe) { WorkingDirectory = dir, UseShellExecute = false };
            start.EnvironmentVariables.Remove("EVEREST_UPDATE_CELESTE_PID");
            foreach (string file in Directory.GetFiles(dir))
                MakeWritable(file);
            int code;
            try {
                using (Process process = Process.Start(start)) {
                    process.WaitForExit();
                    code = process.ExitCode;
                }
            } catch (Win32Exception e) {
                return "Patching could not start: " + e.Message;
            }
            if (code == 0 && GetState(dir) == GameState.Modded15)
                return null;

            string log = Path.Combine(dir, "miniinstaller-log.txt"), tail = "";
            if (File.Exists(log)) {
                // The original is about to be cleaned up together with Everest's files
                string kept = Path.Combine(dir, "lhotse-failed-install-log.txt");
                File.Copy(log, kept, true);
                string[] lines = File.ReadAllLines(kept);
                tail = " Details are in " + Path.GetFileName(kept) + " in the game folder." + Environment.NewLine
                    + string.Join(Environment.NewLine, lines.Skip(Math.Max(0, lines.Length - 12)));
            }
            return "Patching failed (code " + code + ")." + tail;
        }

        private static ZipArchive OpenPackage() {
            Stream payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("main.zip");
            if (payload == null)
                throw new InvalidOperationException("This copy of the setup program was built without its files. Download it again.");
            return new ZipArchive(payload, ZipArchiveMode.Read);
        }

        private static string PackageName(ZipArchiveEntry entry) {
            string name = entry.FullName.Replace('\\', '/');
            if (name.StartsWith("main/"))
                name = name.Substring(5);
            return name.EndsWith("/") ? "" : name;
        }

        private static List<string> PackageFiles() {
            using (ZipArchive zip = OpenPackage())
                return zip.Entries.Select(PackageName).Where(n => n.Length > 0).ToList();
        }

        private static void ExtractPackage(string dir) {
            string root = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
            using (ZipArchive zip = OpenPackage()) {
                foreach (ZipArchiveEntry entry in zip.Entries) {
                    string name = PackageName(entry);
                    if (name.Length == 0)
                        continue;
                    string target = Path.GetFullPath(Path.Combine(root, name));
                    if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("The package has a file with an unsafe path: " + name);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    MakeWritable(target);
                    entry.ExtractToFile(target, true);
                }
            }
        }

        /// <summary>Everest's installer makes Celeste.dll refer to NETCoreifier or MonoMod.</summary>
        private static bool IsPatched(string file) {
            byte[] data = File.ReadAllBytes(file);
            return Contains(data, "NETCoreifier") || Contains(data, "MonoMod.Utils");
        }

        private static bool Contains(byte[] data, string text) {
            byte[] what = Encoding.UTF8.GetBytes(text);
            for (int i = Array.IndexOf(data, what[0]); i >= 0 && i <= data.Length - what.Length; i = Array.IndexOf(data, what[0], i + 1)) {
                int j = 1;
                while (j < what.Length && data[i + j] == what[j])
                    j++;
                if (j == what.Length)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Checks that nothing runs from the game folder or from "orig" (Everest's "restart into vanilla"). A program that is running
        /// can't be opened for writing, whatever name its folder was reached by.
        /// </summary>
        private static void EnsureNotInUse(string dir) {
            foreach (string name in new[] { "Celeste.exe", "Celeste.dll", "FNA.dll", @"orig\Celeste.exe", @"orig\Celeste.dll" }) {
                string path = Path.Combine(dir, name);
                if (!File.Exists(path))
                    continue;
                MakeWritable(path);
                try {
                    using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                } catch (IOException) {
                    throw new InvalidOperationException("Celeste is running, or another program is using " + name + ". Close it and try again.");
                }
            }
        }

        private static IDisposable OnlyOne() {
            Mutex mutex = new Mutex(false, @"Local\Lhotse-Setup");
            bool mine;
            try {
                mine = mutex.WaitOne(0);
            } catch (AbandonedMutexException) {
                mine = true;
            }
            if (!mine) {
                mutex.Dispose();
                throw new InvalidOperationException("Another Lhotse Setup is still busy. Wait until it is finished.");
            }
            return mutex;
        }

        private static bool SameContent(string a, string b) =>
            File.Exists(a) && File.Exists(b) && new FileInfo(a).Length == new FileInfo(b).Length && File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(b));

        private static void MakeWritable(string path) {
            if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
        }

        private static void DeleteFile(string path) {
            MakeWritable(path);
            File.Delete(path);
        }

        /// <summary>Copies a file so that the target is always either the old or the complete new one, even if the power fails.</summary>
        private static void CopyOver(string from, string to) {
            string temp = to + ".tmp";
            if (File.Exists(temp))
                DeleteFile(temp);
            using (FileStream input = File.OpenRead(from))
            using (FileStream output = File.Create(temp)) {
                input.CopyTo(output);
                output.Flush(true);
            }
            MakeWritable(to);
            if (File.Exists(to))
                File.Replace(temp, to, null);
            else
                File.Move(temp, to);
        }

        private static void DeleteDir(string dir) {
            if (!Directory.Exists(dir))
                return;
            if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) {
                Directory.Delete(dir, false);
                return;
            }
            foreach (string file in Directory.GetFiles(dir))
                DeleteFile(file);
            foreach (string sub in Directory.GetDirectories(dir))
                DeleteDir(sub);
            Directory.Delete(dir, false);
        }

        private static void CopyDir(string from, string to) {
            Directory.CreateDirectory(to);
            foreach (string file in Directory.GetFiles(from))
                CopyOver(file, Path.Combine(to, Path.GetFileName(file)));
            foreach (string sub in Directory.GetDirectories(from))
                CopyDir(sub, Path.Combine(to, Path.GetFileName(sub)));
        }
    }
}
