using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Text.RegularExpressions;

namespace Lhotse.Setup {
    internal static class GameFinder {
        /// <summary>All Celeste folders of Steam, itch, Epic and GOG on this computer, those with Celeste 1.5 first.</summary>
        public static List<string> Find() {
            List<string> found = new List<string>();
            foreach (Func<IEnumerable<string>> source in new Func<IEnumerable<string>>[] { Steam, Itch, Epic, Gog }) {
                try {
                    found.AddRange(source());
                } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is SecurityException) {
                    // One store that can't be read must not hide the others
                }
            }
            return found.Where(d => !string.IsNullOrEmpty(d)).Select(d => d.Replace('/', '\\').TrimEnd('\\'))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(d => new { Dir = d, State = StateOf(d) })
                .Where(d => d.State != GameState.NotCeleste)
                .OrderBy(d => Installer.CanInstall(d.State) ? 0 : 1)
                .Select(d => d.Dir)
                .ToList();
        }

        private static GameState StateOf(string dir) {
            try {
                return Installer.GetState(dir);
            } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException) {
                return GameState.NotCeleste;
            }
        }

        private static IEnumerable<string> Steam() {
            string steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string
                ?? Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;
            if (steam == null)
                yield break;
            yield return Path.Combine(steam, "steamapps", "common", "Celeste");
            string libraries = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (File.Exists(libraries))
                foreach (Match m in Regex.Matches(File.ReadAllText(libraries), "\"path\"\\s+\"([^\"]+)\""))
                    yield return Path.Combine(m.Groups[1].Value.Replace("\\\\", "\\"), "steamapps", "common", "Celeste");
        }

        private static IEnumerable<string> Itch() {
            string apps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "itch", "apps");
            return Directory.Exists(apps) ? Directory.GetDirectories(apps, "celeste*") : new string[0];
        }

        private static IEnumerable<string> Epic() {
            string manifests = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
            if (!Directory.Exists(manifests))
                yield break;
            foreach (string file in Directory.GetFiles(manifests, "*.item")) {
                string text = File.ReadAllText(file);
                if (!Regex.IsMatch(text, "\"DisplayName\"\\s*:\\s*\"Celeste\""))
                    continue;
                Match m = Regex.Match(text, "\"InstallLocation\"\\s*:\\s*\"([^\"]+)\"");
                if (m.Success)
                    yield return m.Groups[1].Value.Replace("\\\\", "\\");
            }
        }

        private static IEnumerable<string> Gog() {
            using (RegistryKey games = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games")) {
                if (games == null)
                    yield break;
                foreach (string id in games.GetSubKeyNames())
                    using (RegistryKey game = games.OpenSubKey(id))
                        if (game?.GetValue("gameName") as string == "Celeste")
                            yield return game.GetValue("path") as string;
            }
        }
    }
}
