using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Robuster.Tests;

internal sealed class ModAssemblyFixture
{
    private readonly MetadataBuilder _metadata = new();
    private readonly BlobBuilder _methodBodies = new();
    private readonly EntityHandle _objectType;
    private readonly EntityHandle _modInterface;
    private readonly EntityHandle _missingBase;
    private readonly EntityHandle _harmonyPatch;
    private readonly string _assemblyName;
    private int _nextField = 1;
    private int _nextMethod = 1;

    public ModAssemblyFixture(string assemblyName)
    {
        _assemblyName = assemblyName;
        _metadata.AddModule(0, _metadata.GetOrAddString(assemblyName + ".dll"), _metadata.GetOrAddGuid(Guid.NewGuid()), default, default);
        _metadata.AddAssembly(_metadata.GetOrAddString(assemblyName), new Version(1, 2, 3, 0), default, default, (AssemblyFlags)0, AssemblyHashAlgorithm.None);
        var system = AssemblyReference("System.Runtime");
        var modding = AssemblyReference("Robuster.Modding");
        var missing = AssemblyReference("Missing.Game.Dependency");
        var harmony = AssemblyReference("0Harmony");
        _objectType = _metadata.AddTypeReference(system, _metadata.GetOrAddString("System"), _metadata.GetOrAddString("Object"));
        _modInterface = _metadata.AddTypeReference(modding, _metadata.GetOrAddString("Robuster.Modding"), _metadata.GetOrAddString("IRobusterMod"));
        _missingBase = _metadata.AddTypeReference(missing, _metadata.GetOrAddString("Game.Client"), _metadata.GetOrAddString("UnavailableSystem"));
        _harmonyPatch = _metadata.AddTypeReference(harmony, _metadata.GetOrAddString("HarmonyLib"), _metadata.GetOrAddString("HarmonyPatch"));
        AddType("<Module>", default, TypeAttributes.NotPublic);
    }

    public void AddLegacy(string name = "SubverterPatch", string? title = "Fixture patch", bool mutableMetadata = false)
    {
        AddType(name, _objectType, TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        AddStringField("Name", title, !mutableMetadata);
        AddStringField("Description", "Test patch with unavailable game types", true);
        AddThrowingInitializer();
    }

    public void AddMissingDependencyType() => AddType("UnavailableClientSystem", _missingBase, TypeAttributes.Public);

    public void AddAssemblyRef(string name) => AssemblyReference(name);

    public void AddHarmonyType(bool withAttribute)
    {
        var type = AddType("HarmonyChanges", _objectType, TypeAttributes.Public);
        if (!withAttribute) return;
        var constructor = _metadata.AddMemberReference(_harmonyPatch, _metadata.GetOrAddString(".ctor"), Blob(0x20, 0x00, 0x01));
        _metadata.AddCustomAttribute(type, constructor, Blob(0x01, 0x00, 0x00, 0x00));
    }

    public void AddModern(bool inherited)
    {
        var implementation = AddType(inherited ? "BaseMod" : "ModernMod", _objectType,
            TypeAttributes.Public | (inherited ? TypeAttributes.Abstract : 0));
        _metadata.AddInterfaceImplementation(implementation, _modInterface);
        AddThrowingInitializer();
        if (inherited) AddType("InheritedMod", implementation, TypeAttributes.Public);
    }

    public void AddInstancePatchRecord()
    {
        AddType("MarseyPatch", _objectType, TypeAttributes.Public);
        _metadata.AddFieldDefinition(FieldAttributes.Public, _metadata.GetOrAddString("Name"), Blob(0x06, 0x0E));
        _nextField++;
    }

    public void Save(string path)
    {
        var pe = new ManagedPEBuilder(new PEHeaderBuilder(imageCharacteristics: Characteristics.ExecutableImage | Characteristics.Dll),
            new MetadataRootBuilder(_metadata), _methodBodies, flags: CorFlags.ILOnly);
        var output = new BlobBuilder();
        pe.Serialize(output);
        using var stream = File.Create(path);
        output.WriteContentTo(stream);
    }

    private TypeDefinitionHandle AddType(string name, EntityHandle baseType, TypeAttributes attributes) =>
        _metadata.AddTypeDefinition(attributes, default, _metadata.GetOrAddString(name), baseType,
            MetadataTokens.FieldDefinitionHandle(_nextField), MetadataTokens.MethodDefinitionHandle(_nextMethod));

    private void AddStringField(string name, string? value, bool literal)
    {
        var attributes = FieldAttributes.Public | FieldAttributes.Static;
        if (literal) attributes |= FieldAttributes.Literal | FieldAttributes.HasDefault;
        var field = _metadata.AddFieldDefinition(attributes, _metadata.GetOrAddString(name), Blob(0x06, 0x0E));
        _nextField++;
        if (literal) _metadata.AddConstant(field, value);
    }

    private void AddThrowingInitializer()
    {
        var instructions = new BlobBuilder();
        instructions.WriteByte(0x14);
        instructions.WriteByte(0x7A);
        var encoder = new InstructionEncoder(instructions);
        _methodBodies.Align(4);
        var body = new MethodBodyStreamEncoder(_methodBodies).AddMethodBody(encoder);
        _metadata.AddMethodDefinition(MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName,
            MethodImplAttributes.IL, _metadata.GetOrAddString(".cctor"), Blob(0x00, 0x00, 0x01), body, MetadataTokens.ParameterHandle(1));
        _nextMethod++;
    }

    private AssemblyReferenceHandle AssemblyReference(string name) =>
        _metadata.AddAssemblyReference(_metadata.GetOrAddString(name), new Version(1, 0, 0, 0), default, default, (AssemblyFlags)0, default);

    private BlobHandle Blob(params byte[] bytes) => _metadata.GetOrAddBlob(bytes);
}
