using System.Reflection;
using System.Reflection.Metadata;
using System.Text;

namespace Robuster.Modding.Analysis;

public static class MetadataHelper
{
    public static bool IsConcrete(TypeDefinition type) =>
        (type.Attributes & (TypeAttributes.Interface | TypeAttributes.Abstract)) == 0;

    public static bool ImplementsModContract(MetadataReader reader, TypeDefinitionHandle handle, HashSet<TypeDefinitionHandle> visited)
    {
        if (!visited.Add(handle)) return false;
        var type = reader.GetTypeDefinition(handle);
        foreach (var implementationHandle in type.GetInterfaceImplementations())
        {
            var implementation = reader.GetInterfaceImplementation(implementationHandle);
            if (TypeName(reader, implementation.Interface) == "Robuster.Modding.IRobusterMod") return true;
            if (implementation.Interface.Kind == HandleKind.TypeDefinition &&
                ImplementsModContract(reader, (TypeDefinitionHandle)implementation.Interface, visited)) return true;
        }
        return !type.BaseType.IsNil && type.BaseType.Kind == HandleKind.TypeDefinition &&
               ImplementsModContract(reader, (TypeDefinitionHandle)type.BaseType, visited);
    }

    public static bool IsLegacyMarker(MetadataReader reader, TypeDefinitionHandle handle)
    {
        var type = reader.GetTypeDefinition(handle);
        var name = reader.GetString(type.Name);
        if (!name.Equals("MarseyPatch", StringComparison.OrdinalIgnoreCase) &&
            !name.Equals("SubverterPatch", StringComparison.OrdinalIgnoreCase)) return false;
        if ((type.Attributes & TypeAttributes.Interface) != 0) return false;

        return type.GetFields().Any(fieldHandle =>
        {
            var field = reader.GetFieldDefinition(fieldHandle);
            var fieldName = reader.GetString(field.Name);
            return (field.Attributes & FieldAttributes.Static) != 0 &&
                   (fieldName.Equals("Name", StringComparison.OrdinalIgnoreCase) || fieldName.Equals("Description", StringComparison.OrdinalIgnoreCase));
        }) || type.GetProperties().Any(propertyHandle =>
        {
            var property = reader.GetPropertyDefinition(propertyHandle);
            var getter = property.GetAccessors().Getter;
            return reader.GetString(property.Name).Equals("Name", StringComparison.OrdinalIgnoreCase) && !getter.IsNil &&
                   (reader.GetMethodDefinition(getter).Attributes & MethodAttributes.Static) != 0;
        });
    }

    public static string? ReadStringConstant(MetadataReader reader, TypeDefinition type, string name)
    {
        foreach (var handle in type.GetFields())
        {
            var field = reader.GetFieldDefinition(handle);
            if (!reader.GetString(field.Name).Equals(name, StringComparison.OrdinalIgnoreCase) ||
                (field.Attributes & (FieldAttributes.Static | FieldAttributes.Literal)) != (FieldAttributes.Static | FieldAttributes.Literal)) continue;
            var constantHandle = field.GetDefaultValue();
            if (constantHandle.IsNil) continue;
            var constant = reader.GetConstant(constantHandle);
            if (constant.TypeCode == ConstantTypeCode.String) return Encoding.Unicode.GetString(reader.GetBlobBytes(constant.Value));
        }
        return null;
    }

    public static string? ReadAssemblyString(MetadataReader reader, string attributeName)
    {
        foreach (var handle in reader.GetAssemblyDefinition().GetCustomAttributes())
        {
            var attribute = reader.GetCustomAttribute(handle);
            if (AttributeTypeName(reader, attribute) != "System.Reflection." + attributeName) continue;
            var blob = reader.GetBlobReader(attribute.Value);
            if (blob.ReadUInt16() == 1) return blob.ReadSerializedString();
        }
        return null;
    }

    public static List<string> ReadCustomAttributeStrings(MetadataReader reader, CustomAttribute attribute)
    {
        var result = new List<string>();
        try
        {
            var blob = reader.GetBlobReader(attribute.Value);
            if (blob.Length < 2) return result;
            var prolog = blob.ReadUInt16();
            if (prolog != 1) return result;

            while (blob.RemainingBytes > 0)
            {
                var b = blob.ReadByte();
                if (b == 0xFF) continue;
                blob.Offset--;
                if (blob.TryReadCompressedInteger(out var len))
                {
                    if (len > 0 && len <= blob.RemainingBytes)
                    {
                        var bytes = blob.ReadBytes(len);
                        var text = Encoding.UTF8.GetString(bytes);
                        if (text.Length > 0 && text.All(c => c is >= ' ' or '\t'))
                        {
                            var commaIdx = text.IndexOf(',');
                            if (commaIdx > 0 && text.Contains('.')) text = text[..commaIdx].Trim();
                            result.Add(text);
                        }
                    }
                    else break;
                }
                else break;
            }
        }
        catch
        {
            // Ignore corrupted or irregular blobs
        }
        return result;
    }

    public static int CountHarmonyPatches(MetadataReader reader)
    {
        var count = 0;
        foreach (var typeHandle in reader.TypeDefinitions)
        {
            var type = reader.GetTypeDefinition(typeHandle);
            count += Count(type.GetCustomAttributes());
            foreach (var methodHandle in type.GetMethods()) count += Count(reader.GetMethodDefinition(methodHandle).GetCustomAttributes());
        }
        return count;

        int Count(CustomAttributeHandleCollection attributes) => attributes.Count(handle =>
            AttributeTypeName(reader, reader.GetCustomAttribute(handle)) == "HarmonyLib.HarmonyPatch");
    }

    public static string AttributeTypeName(MetadataReader reader, CustomAttribute attribute) => attribute.Constructor.Kind switch
    {
        HandleKind.MemberReference => TypeName(reader, reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent),
        HandleKind.MethodDefinition => FullTypeName(reader, reader.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor).GetDeclaringType()),
        _ => ""
    };

    public static string TypeName(MetadataReader reader, EntityHandle handle) => handle.Kind switch
    {
        HandleKind.TypeReference => ReferenceTypeName(reader, (TypeReferenceHandle)handle),
        HandleKind.TypeDefinition => FullTypeName(reader, (TypeDefinitionHandle)handle),
        _ => ""
    };

    public static string ReferenceTypeName(MetadataReader reader, TypeReferenceHandle handle)
    {
        var type = reader.GetTypeReference(handle);
        var name = reader.GetString(type.Name);
        var typeNamespace = reader.GetString(type.Namespace);
        return string.IsNullOrEmpty(typeNamespace) ? name : typeNamespace + "." + name;
    }

    public static string FullTypeName(MetadataReader reader, TypeDefinitionHandle handle)
    {
        var type = reader.GetTypeDefinition(handle);
        var name = reader.GetString(type.Name);
        var declaringType = type.GetDeclaringType();
        if (!declaringType.IsNil) return FullTypeName(reader, declaringType) + "+" + name;
        var typeNamespace = reader.GetString(type.Namespace);
        return string.IsNullOrEmpty(typeNamespace) ? name : typeNamespace + "." + name;
    }

    public static bool IsDelegate(MetadataReader reader, TypeDefinition type)
    {
        if (type.BaseType.IsNil) return false;
        var baseTypeName = TypeName(reader, type.BaseType);
        return baseTypeName is "System.MulticastDelegate" or "System.Delegate";
    }

    public static bool HasStaticPatchMethod(MetadataReader reader, TypeDefinition type)
    {
        foreach (var methodHandle in type.GetMethods())
        {
            var method = reader.GetMethodDefinition(methodHandle);
            if ((method.Attributes & MethodAttributes.Static) == 0) continue;
            var name = reader.GetString(method.Name);
            if (name is "Patch" or "PatchAll" or "Initialize" or "Preload" or "TargetMethod" or "Prepare")
                return true;
        }
        return false;
    }
}
