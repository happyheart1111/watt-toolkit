#if WTTS_NATIVE_AOT
extern alias AcceleratorPlugin;

namespace BD.WTTS;

partial class Program
{
    static void RegisterBuiltInPlugins()
    {
        Plugins.PluginsCore.RegisterBuiltInPlugins(
            (AssemblyInfo.Accelerator, static () => new AcceleratorPlugin::BD.WTTS.Plugins.Plugin()));
    }
}
#endif
