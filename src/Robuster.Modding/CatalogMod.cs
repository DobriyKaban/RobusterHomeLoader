using System.Reflection;

namespace Robuster.Modding;

public sealed class CatalogMod(ModDescriptor descriptor) : IRobusterMod
{
    private IRobusterMod? _runtime;

    public ModDescriptor Descriptor { get; } = descriptor;
    public string Id => Descriptor.Id;
    public string Name => Descriptor.Name;
    public string Version => Descriptor.Version;
    public string Description => Descriptor.Description;
    public bool IsEnabled { get; set; } = true;
    public string AssemblyPath => Descriptor.AssemblyPath;
    public string? FilePath => Descriptor.AssemblyPath;
    public string? EntryPointType => Descriptor.EntryPointType;
    public ModFormat Format => Descriptor.Format;
    public IReadOnlyList<ModHookInfo> Hooks => Descriptor.Hooks;

    public void OnPreload(IModContext context)
    {
        if (!IsEnabled) return;
        _runtime ??= CreateRuntime();
        _runtime.OnPreload(context);
    }

    public void OnEngineLoaded(IModContext context)
    {
        if (!IsEnabled) return;
        _runtime ??= CreateRuntime();
        _runtime.OnEngineLoaded(context);
    }

    private IRobusterMod CreateRuntime()
    {
        var assembly = Assembly.LoadFrom(AssemblyPath);
        if (Format == ModFormat.Harmony) return new HarmonyAssemblyMod(Descriptor, assembly);
        var type = assembly.GetType(EntryPointType!, throwOnError: true)!;
        if (Format is ModFormat.Marsey or ModFormat.Subverter) return new LegacyMarseyAdapter(assembly, type);
        return Activator.CreateInstance(type) as IRobusterMod ??
               throw new InvalidOperationException($"Тип {EntryPointType} не реализует IRobusterMod.");
    }

    private sealed class HarmonyAssemblyMod(ModDescriptor descriptor, Assembly assembly) : IRobusterMod
    {
        public string Id => descriptor.Id;
        public string Name => descriptor.Name;
        public string Version => descriptor.Version;
        public string Description => descriptor.Description;
        public bool IsEnabled { get; set; } = true;
        public void OnPreload(IModContext context) { }
        public void OnEngineLoaded(IModContext context) => context.Harmony.PatchAll(assembly);
    }
}
