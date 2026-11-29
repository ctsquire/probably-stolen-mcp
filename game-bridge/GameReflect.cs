namespace ProbablyStolenMcpBridge
{
    /// <summary>
    /// Reads a game member when the scanner cannot be shown a literal type: compiler-generated
    /// dialogue closures, and GridShape, which this compiler cannot name. ModReflect checks the
    /// member at the call and needs no capability. A missing member comes back as not found.
    /// </summary>
    internal static class GameReflect
    {
        internal static bool Has(object target, string name)
        {
            if (target == null) return false;
            try { return ModReflect.Has(target, name); }
            catch (ModReflectAccessException) { return false; }
        }

        internal static bool TryGet(object target, string name, out object raw)
        {
            raw = null;
            if (!Has(target, name)) return false;
            try
            {
                raw = ModReflect.Get<object>(target, name);
                return true;
            }
            catch (ModReflectAccessException) { return false; }
        }

        internal static bool TryCall(object target, string name, out object raw, params object[] args)
        {
            raw = null;
            if (!Has(target, name)) return false;
            try
            {
                raw = ModReflect.Call(target, name, args);
                return true;
            }
            catch (ModReflectAccessException) { return false; }
        }
    }
}
