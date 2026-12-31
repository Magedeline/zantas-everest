using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace Lhotse.Setup {
    internal static class Program {
        public const string Site = "https://magedeline.github.io/zantas-everest/";
        public const string OfficialSite = "https://everestapi.github.io/";

        public static string EverestVersion => Assembly.GetExecutingAssembly()
            .GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "EverestVersion")?.Value ?? "dev";

        // Without arguments: the window. Unattended: Lhotse-Setup.exe --install|--uninstall --dir "<Celeste folder>"
        // (exit code 0 = done; the steps are in lhotse-setup-log.txt in that folder).
        [STAThread]
        private static int Main(string[] args) {
            int dirArg = Array.IndexOf(args, "--dir");
            bool install = args.Contains("--install"), uninstall = args.Contains("--uninstall");
            if (install || uninstall) {
                if (install == uninstall || dirArg < 0 || dirArg + 1 >= args.Length)
                    return 2;
                string dir = args[dirArg + 1];
                void Log(string line) {
                    try {
                        File.AppendAllText(Path.Combine(dir, "lhotse-setup-log.txt"), line + Environment.NewLine);
                    } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException) {
                        // Only the exit code is left to tell
                    }
                }
                try {
                    dir = Path.GetFullPath(dir);
                    if (install)
                        Installer.Install(dir, Log);
                    else
                        Installer.Uninstall(dir, Log);
                    return 0;
                } catch (Exception e) {
                    Log("ERROR: " + e.Message);
                    return 1;
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
            return 0;
        }
    }
}
