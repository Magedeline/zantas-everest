using Mono.Cecil;
using Mono.Cecil.Cil;
using MonoMod;
using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using CustomAttributeNamedArgument = Mono.Cecil.CustomAttributeNamedArgument;

namespace NETCoreifier {
    public static class Coreifier {

        public static void ConvertToNetCore(MonoModder modder, bool sharedDeps = false, bool preventInlining = true)
            => ConvertToNetCore(modder.Module, modder.AssemblyResolver, sharedDeps, preventInlining, msg => modder.Log("[NETCoreifier] " + msg), msg => modder.LogVerbose("[NETCoreifier] " + msg));

        public static void ConvertToNetCore(string inputAsm, string outputAsm = null) {
            ModuleDefinition module = null;
            try {
                // Read the module
                ReaderParameters readerParams = new(ReadingMode.Immediate)  { ReadSymbols = true };
                try {
                    module = ModuleDefinition.ReadModule(inputAsm, readerParams);
                } catch (SymbolsNotFoundException) {
                    readerParams.ReadSymbols = false;
                    module = ModuleDefinition.ReadModule(inputAsm, readerParams);
                } catch (SymbolsNotMatchingException) {
                    readerParams.ReadSymbols = false;
                    module = ModuleDefinition.ReadModule(inputAsm, readerParams);
                }

                // Convert the module
                ConvertToNetCore(module);

                // Celeste 1.5+ is already a .NET Core assembly, so the conversion above left its methods alone
                PreventInlining(module);

                // Write the converted module
                module.Write(outputAsm ?? inputAsm, new WriterParameters() { WriteSymbols = readerParams.ReadSymbols });
            } finally {
                module?.Dispose();
            }
        }

        public static void ConvertToNetCore(ModuleDefinition module, IAssemblyResolver asmResolver = null, bool sharedDeps = false, bool preventInlining = true, Action<string> logCb = null, Action<string> logVerboseCb = null) {
            module.RuntimeVersion = System.Reflection.Assembly.GetExecutingAssembly().ImageRuntimeVersion;

            // Clear 32 bit flags
            module.Attributes &= ~(ModuleAttributes.Required32Bit | ModuleAttributes.Preferred32Bit);

            // Patch target framework attribute
            bool isFrameworkModule = false;
            TargetFrameworkAttribute attr = System.Reflection.Assembly.GetExecutingAssembly().GetCustomAttribute<TargetFrameworkAttribute>();
            CustomAttribute moduleAttr = module.Assembly.CustomAttributes.FirstOrDefault(a => a.AttributeType.FullName == typeof(TargetFrameworkAttribute).FullName);
            if (moduleAttr != null) {
                if (((string) moduleAttr.ConstructorArguments[0].Value).StartsWith(".NETFramework"))
                    isFrameworkModule = true;

                if (attr != null) {
                    moduleAttr.ConstructorArguments[0] = new CustomAttributeArgument(module.ImportReference(typeof(string)), attr.FrameworkName);
                    moduleAttr.Properties.Clear();
                    moduleAttr.Properties.Add(new CustomAttributeNamedArgument(nameof(attr.FrameworkDisplayName), new CustomAttributeArgument(module.ImportReference(typeof(string)), attr.FrameworkDisplayName)));
                }
            } else {
                // Fall back to assembly references
                isFrameworkModule = module.AssemblyReferences.Any(asmRef => asmRef.Name == "mscorlib") && !module.AssemblyReferences.Any(asmRef => asmRef.Name == "System.Runtime");
            }

            if (isFrameworkModule) {
                // Patch debuggable attribute
                // We can't get the attribute from our own assembly (because it's a temporary MonoMod one), so get it from the entry assembly (which is MiniInstaller)
                DebuggableAttribute everestAttr = Assembly.GetEntryAssembly().GetCustomAttribute<DebuggableAttribute>();
                CustomAttribute celesteAttr = module.Assembly.CustomAttributes.FirstOrDefault(a => a.AttributeType.FullName == typeof(DebuggableAttribute).FullName);
                if (celesteAttr != null && everestAttr != null) {
                    celesteAttr.ConstructorArguments[0] = new CustomAttributeArgument(module.ImportReference(typeof(DebuggableAttribute.DebuggingModes)), everestAttr.DebuggingFlags);
                }

                // Relink legacy framework code
                using (NetFrameworkModder modder = new NetFrameworkModder() {
                    Module = module,

                    MissingDependencyThrow = false,
                    SharedDependencies = sharedDeps,

                    AssemblyResolver = asmResolver,
                    SharedAssemblyResolver = asmResolver != null,

                    PreventInlining = preventInlining,

                    LogCallback = logCb,
                    LogVerboseCallback = logVerboseCb
                }) {
                    modder.MapDependencies();
                    modder.AutoPatch();
                }
            }
        }

        /// <summary>
        /// Makes the JIT optimize a module that was released as a debug build. Debug builds never inline, and hooks may rely on that,
        /// so its methods stay that way.
        /// </summary>
        /// <returns>true if the module was a debug build</returns>
        public static bool OptimizeDebugBuild(ModuleDefinition module) {
            CustomAttribute attr = module.Assembly.CustomAttributes.FirstOrDefault(a => a.AttributeType.FullName == typeof(DebuggableAttribute).FullName);
            if (attr == null || attr.ConstructorArguments.Count != 1 || attr.ConstructorArguments[0].Value is not int modes)
                return false;
            if ((modes & (int) DebuggableAttribute.DebuggingModes.DisableOptimizations) == 0)
                return false;

            attr.ConstructorArguments[0] = new CustomAttributeArgument(attr.ConstructorArguments[0].Type, modes & ~(int) DebuggableAttribute.DebuggingModes.DisableOptimizations);
            PreventInlining(module, 0);
            return true;
        }

        /// <summary>
        /// Stops the JIT from inlining the methods of a module which is already built for .NET Core, so that hooks on them always run.
        /// Framework modules get the same treatment (with the same size limit) from <see cref="NetFrameworkModder"/>.
        /// </summary>
        private static void PreventInlining(ModuleDefinition module, int minCodeSize = 20) {
            foreach (TypeDefinition type in module.GetTypes())
                foreach (MethodDefinition method in type.Methods)
                    if (method.HasBody && method.Body.CodeSize >= minCodeSize && (method.ImplAttributes & Mono.Cecil.MethodImplAttributes.AggressiveInlining) == 0)
                        method.ImplAttributes |= Mono.Cecil.MethodImplAttributes.NoInlining;
        }

    }
}