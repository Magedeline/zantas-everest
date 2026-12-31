using MonoMod.Core.Platforms;
using System.Reflection;

namespace Celeste.Mod.Helpers.LegacyMonoMod {
    internal static class LegacyDetourTargetHelper {

        public static MethodBase GetRealDetourTarget(MethodBase from, MethodBase to) {
            // Newer MonoMod versions (needed for .NET 10) want to know how the arguments line up.
            // Legacy detours only ever knew two cases: same shape, or an instance method detoured to a static one taking "this" first.
            AbiArgumentMap map = !from.IsStatic && to.IsStatic ? AbiArgumentMap.InstanceToStatic : AbiArgumentMap.Identity;
            return PlatformTriple.Current.GetRealDetourTarget(from, to, map);
        }

    }
}
