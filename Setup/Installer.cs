using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;

namespace Lhotse.Setup {
    internal enum GameState { NotCeleste, OldCeleste, Vanilla15, Modded15, Broken15 }

    internal static class Installer {
        private const string ManifestName = "lhotse-files.txt";

        // Made by MiniInstaller or by the game, so they are not in the package
        private static readonly string[] GeneratedFiles = {
            "MMHOOK_Celeste.dll", "MMHOOK_Celeste.pdb", "Celeste.runtimeconfig.json", "Celeste.deps.json", "Celeste.pdb",
            "BuildIsFNA.txt", "BuildIsXNA.txt", "miniinstaller-log.txt", "everest-launch.txt", "Steamworks.NET.dll"
        };
        private static readonly string[] GeneratedDirs = {
            "lib64-win-x64", "lib64-win-x86", "everest-lib", "EverestSplash", "piton-apphosts", "MiniInstallerWorkspace", "runtimes"
        };

        public static GameState GetState(string dir) {
            if (string.IsNullOrWhiteSpace(dir) || !File.Exists(Path.Combine(dir, "Celeste.exe")))
                return GameState.NotCeleste;

            string dll = Path.Combine(dir, "Celeste.dll");
            string origDll = Path.Combine(dir, "orig", "Celeste.dll");
            if (!File.Exists(dll))
                return File.Exists(origDll) ? GameState.Broken15 : GameState.OldCeleste;
            if (!IsPatched(dll))
                // Celeste 1.4 has no Celeste.dll of its own, and only 1.5 uses SDL3
                return File.Exists(Path.Combine(dir, "SDL3.dll")) ? GameState.Vanilla15 : GameState.OldCeleste;
            if (File.Exists(origDll))
                return IsPatched(origDll) ? GameState.Broken15 : GameState.Modded15;
            return File.Exists(Path.Combine(dir, "orig", "Celeste.exe")) ? GameState.OldCeleste : GameState.Broken15;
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

        public static void Install(string dir, Action<string> log) {
            switch (GetState(dir)) {
                case GameState.NotCeleste:
                    throw new InvalidOperationException("There is no Celeste.exe in that folder.");
                case GameState.OldCeleste:
                    throw new InvalidOperationException("This is an older version of Celeste. Lhotse only works with Celeste 1.5. For older versions, use the official Everest: " + Program.OfficialSite);
                case GameState.Broken15:
                    throw new InvalidOperationException("The original game files are missing, so there is nothing to install on. In Steam, choose Properties > Installed Files > Verify integrity of game files, then try again.");
            }
            EnsureNotRunning(dir);

            string orig = Path.Combine(dir, "orig");
            string dll = Path.Combine(dir, "Celeste.dll");
            bool vanilla = !IsPatched(dll);
            if (vanilla && Directory.Exists(orig) && !SameContent(dll, Path.Combine(orig, "Celeste.dll"))) {
                // The game was updated since the backup was made. Installing on the old backup would bring the old game back.
                string old = orig + "-old-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                log("The game was updated. The old backup is kept in " + Path.GetFileName(old) + ".");
                Directory.Move(orig, old);
            }

            using (Stream payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("main.zip")) {
                if (payload == null)
                    throw new InvalidOperationException("This copy of the setup program was built without its files. Download it again.");

                using (ZipArchive zip = new ZipArchive(payload, ZipArchiveMode.Read)) {
                    List<KeyValuePair<string, ZipArchiveEntry>> files = new List<KeyValuePair<string, ZipArchiveEntry>>();
                    string root = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
                    foreach (ZipArchiveEntry entry in zip.Entries) {
                        string name = entry.FullName.Replace('\\', '/');
                        if (name.StartsWith("main/"))
                            name = name.Substring(5);
                        if (name.Length == 0 || name.EndsWith("/"))
                            continue;
                        if (!Path.GetFullPath(Path.Combine(root, name)).StartsWith(root, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("The package has a file with an unsafe path: " + name);
                        files.Add(new KeyValuePair<string, ZipArchiveEntry>(name, entry));
                    }

                    if (vanilla) {
                        // Everest's installer backs up the game's code and libraries. Also keep anything else that gets replaced.
                        Directory.CreateDirectory(orig);
                        foreach (string name in files.Select(f => f.Key).Where(n => !n.Contains("/")).Concat(GeneratedFiles)) {
                            string from = Path.Combine(dir, name), to = Path.Combine(orig, name);
                            if (File.Exists(from) && !File.Exists(to))
                                File.Copy(from, to);
                        }
                    }

                    log("Copying " + files.Count + " files...");
                    File.WriteAllLines(Path.Combine(dir, ManifestName), files.Select(f => f.Key));
                    foreach (KeyValuePair<string, ZipArchiveEntry> file in files) {
                        string target = Path.Combine(dir, file.Key.Replace('/', '\\'));
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        file.Value.ExtractToFile(target, true);
                    }
                }
            }

            log("Patching the game. The first time, this also downloads Microsoft's .NET runtime, so it can take a few minutes...");
            string exe = Path.Combine(dir, Environment.Is64BitOperatingSystem ? "MiniInstaller-win64.exe" : "MiniInstaller-win.exe");
            ProcessStartInfo start = new ProcessStartInfo(exe) { WorkingDirectory = dir, UseShellExecute = false };
            start.EnvironmentVariables.Remove("EVEREST_UPDATE_CELESTE_PID");
            using (Process process = Process.Start(start)) {
                process.WaitForExit();
                if (process.ExitCode != 0 || GetState(dir) != GameState.Modded15)
                    throw new InvalidOperationException("Patching failed (code " + process.ExitCode + "). Details are in miniinstaller-log.txt in the game folder."
                        + Environment.NewLine + LogTail(Path.Combine(dir, "miniinstaller-log.txt")));
            }
            log("Done. Start Celeste the way you always do; mods go in the Mods folder.");
        }

        public static void Uninstall(string dir, Action<string> log) {
            GameState state = GetState(dir);
            if (state != GameState.Modded15)
                throw new InvalidOperationException(state == GameState.Vanilla15 ? "Everest is not installed here." : "There is no backup of the original Celeste 1.5 in this folder.");
            EnsureNotRunning(dir);

            string orig = Path.Combine(dir, "orig");
            log("Removing Everest's files...");
            HashSet<string> remove = new HashSet<string>(GeneratedFiles, StringComparer.OrdinalIgnoreCase);
            string manifest = Path.Combine(dir, ManifestName);
            if (File.Exists(manifest))
                remove.UnionWith(File.ReadAllLines(manifest).Where(n => n.Length > 0 && !n.Contains("/")));
            foreach (string name in remove)
                File.Delete(Path.Combine(dir, Path.GetFileName(name)));
            foreach (string name in GeneratedDirs)
                if (Directory.Exists(Path.Combine(dir, name)))
                    Directory.Delete(Path.Combine(dir, name), true);

            log("Putting the original game files back...");
            foreach (string file in Directory.GetFiles(orig))
                File.Copy(file, Path.Combine(dir, Path.GetFileName(file)), true);
            foreach (string name in new[] { "lib", "lib64" })
                if (Directory.Exists(Path.Combine(orig, name)))
                    CopyDir(Path.Combine(orig, name), Path.Combine(dir, name));

            if (GetState(dir) != GameState.Vanilla15)
                throw new InvalidOperationException("The original files were copied back, but the game does not look right. Verify the game's files in Steam. The backup is still in \"orig\".");

            // "orig" holds links to the real Content and Saves folders: remove the links themselves first, never what they point to.
            bool ownSaves = false;
            foreach (string name in new[] { "Content", "Saves" }) {
                string path = Path.Combine(orig, name);
                if (!Directory.Exists(path))
                    continue;
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    Directory.Delete(path, false);
                else if (name == "Saves")
                    ownSaves = true;
            }
            if (ownSaves)
                log("The folder \"orig\" was kept, because it has save files of its own.");
            else
                Directory.Delete(orig, true);
            File.Delete(manifest);
            log("Done. Celeste is back to normal. Your Mods and Saves folders were not touched.");
        }

        private static void EnsureNotRunning(string dir) {
            foreach (Process process in Process.GetProcessesByName("Celeste")) {
                using (process) {
                    string path = null;
                    try { path = process.MainModule.FileName; } catch (Exception) { /* no access: assume it is this one */ }
                    if (path == null || string.Equals(Path.GetDirectoryName(path), Path.GetFullPath(dir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Celeste is running. Close it and try again.");
                }
            }
        }

        private static bool SameContent(string a, string b) =>
            File.Exists(a) && File.Exists(b) && new FileInfo(a).Length == new FileInfo(b).Length && File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(b));

        private static void CopyDir(string from, string to) {
            Directory.CreateDirectory(to);
            foreach (string file in Directory.GetFiles(from))
                File.Copy(file, Path.Combine(to, Path.GetFileName(file)), true);
            foreach (string sub in Directory.GetDirectories(from))
                CopyDir(sub, Path.Combine(to, Path.GetFileName(sub)));
        }

        private static string LogTail(string file) {
            if (!File.Exists(file))
                return "";
            string[] lines = File.ReadAllLines(file);
            return string.Join(Environment.NewLine, lines.Skip(Math.Max(0, lines.Length - 12)));
        }
    }
}
