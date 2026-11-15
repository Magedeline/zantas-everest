namespace Celeste.Mod {
    public static partial class Everest {

        /// <summary>
        /// Lhotse fork identity. Lhotse stays API-compatible with Everest: the Everest
        /// class, its version fields and the Celeste.Mod namespace keep their names,
        /// so mods built against Everest load unchanged. Mods can check
        /// <see cref="Lhotse.IsLhotse"/> via reflection to detect the fork.
        /// </summary>
        public static partial class Lhotse {
            // Consts on purpose: no static initializer, so Everest.VersionString
            // remains the first thing set up by the Everest class constructor.
            public const bool IsLhotse = true;
            public const string Name = "Lhotse";
            public const string VersionString = "0.1.0";
        }

    }
}
