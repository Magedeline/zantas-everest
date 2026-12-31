using FMOD;
using FMOD.Studio;
using System;

namespace Celeste.Mod.Helpers {
    /// <summary>
    /// Bridges the FMOD wrapper differences between Celeste 1.4 (FMOD 1.10, handles are classes)
    /// and Celeste 1.5 (FMOD 2.03, handles are structs, so they can no longer be null).
    /// </summary>
    internal static class FmodCompat {

#if CELESTE_1_5
        public static bool IsSet(this EventInstance instance) => instance.hasHandle();
        public static bool IsSet(this EventDescription desc) => desc.hasHandle();
        public static bool IsSet(this Bank bank) => bank.hasHandle();
        public static bool IsSet(this FMOD.Studio.System system) => system.hasHandle();

        // FMOD.GUID and System.Guid are both the plain 16 byte Windows GUID layout.
        private static unsafe Guid ToGuid(GUID id) => *(Guid*) &id;
        private static unsafe GUID ToFmod(Guid id) => *(GUID*) &id;

        public static RESULT GetGuid(this EventDescription desc, out Guid id) {
            RESULT result = desc.getID(out GUID raw);
            id = ToGuid(raw);
            return result;
        }

        public static RESULT GetGuid(this Bank bank, out Guid id) {
            RESULT result = bank.getID(out GUID raw);
            id = ToGuid(raw);
            return result;
        }

        public static RESULT GetEventByGuid(this FMOD.Studio.System system, Guid id, out EventDescription desc)
            => system.getEventByID(ToFmod(id), out desc);

        public static RESULT SetParam(this EventInstance instance, string name, float value)
            => instance.setParameterByName(name, value);

        public static RESULT GetParam(this EventInstance instance, string name, out float value, out float finalValue)
            => instance.getParameterByName(name, out value, out finalValue);

        public static RESULT GetParamCount(this EventDescription desc, out int count)
            => desc.getParameterDescriptionCount(out count);

        public static RESULT GetParamByIndex(this EventDescription desc, int index, out PARAMETER_DESCRIPTION param)
            => desc.getParameterDescriptionByIndex(index, out param);

        public static RESULT GetParamByName(this EventDescription desc, string name, out PARAMETER_DESCRIPTION param)
            => desc.getParameterDescriptionByName(name, out param);
#else
        public static bool IsSet(this EventInstance instance) => instance != null;
        public static bool IsSet(this EventDescription desc) => desc != null;
        public static bool IsSet(this Bank bank) => bank != null;
        public static bool IsSet(this FMOD.Studio.System system) => system != null;

        public static RESULT GetGuid(this EventDescription desc, out Guid id) => desc.getID(out id);
        public static RESULT GetGuid(this Bank bank, out Guid id) => bank.getID(out id);

        public static RESULT GetEventByGuid(this FMOD.Studio.System system, Guid id, out EventDescription desc)
            => system.getEventByID(id, out desc);

        public static RESULT SetParam(this EventInstance instance, string name, float value)
            => instance.setParameterValue(name, value);

        public static RESULT GetParam(this EventInstance instance, string name, out float value, out float finalValue)
            => instance.getParameterValue(name, out value, out finalValue);

        public static RESULT GetParamCount(this EventDescription desc, out int count)
            => desc.getParameterCount(out count);

        public static RESULT GetParamByIndex(this EventDescription desc, int index, out PARAMETER_DESCRIPTION param)
            => desc.getParameterByIndex(index, out param);

        public static RESULT GetParamByName(this EventDescription desc, string name, out PARAMETER_DESCRIPTION param)
            => desc.getParameter(name, out param);
#endif

    }
}
