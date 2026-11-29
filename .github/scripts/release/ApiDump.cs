// ApiDump.cs - public API surface dumper for the release preflight.
//
// .NET 10 file-based program, in-box System.Reflection.Metadata only (no #:package).
//   dotnet run .github/scripts/release/ApiDump.cs -- <assembly> [<assembly> ...]
//
// Output (UTF-8, LF, stdout): a format header, then one section "=== <index>" per
// argument (the index of the argument, never its path). Within a section the lines are
// sorted ordinally. The dump covers the public and protected surface: types, members,
// signatures, generic parameters and constraints, parameter defaults, [Obsolete]
// (message and error flag) and constant values (enum members, constants).
// It deliberately contains no MVID, timestamp, file version or metadata-table order, and
// nothing is whitelisted: the output is a pure function of the public surface.
// Bump DumpFormatVersion on every change to the output, so dumps of different tool
// versions are never compared (the format header line differs).

using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;

if (args.Length == 0)
{
    Console.Error.WriteLine("usage: dotnet run ApiDump.cs -- <assembly> [<assembly> ...]");
    return 2;
}

var output = new StringBuilder();
output.Append("# apidump-format ").Append(SurfaceDumper.DumpFormatVersion).Append('\n');
for (var i = 0; i < args.Length; i++)
{
    output.Append("=== ").Append(i).Append('\n');
    try
    {
        foreach (var line in SurfaceDumper.Dump(args[i]))
        {
            output.Append(line).Append('\n');
        }
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"ApiDump failed for argument {i}: {ex.GetType().Name}: {ex.Message}");
        return 1;
    }
}

var bytes = new UTF8Encoding(false).GetBytes(output.ToString());
using (var stdout = Console.OpenStandardOutput())
{
    stdout.Write(bytes, 0, bytes.Length);
}

return 0;

static class SurfaceDumper
{
    public const int DumpFormatVersion = 1;

    public static List<string> Dump(string path)
    {
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        var lines = new List<string>();
        if (!pe.HasMetadata)
        {
            lines.Add("no-metadata");
            return lines;
        }

        var reader = pe.GetMetadataReader();
        var writer = new SurfaceWriter(reader, lines);
        writer.Write();
        lines.Sort(StringComparer.Ordinal);
        return lines;
    }
}

sealed class SurfaceWriter
{
    readonly MetadataReader _r;
    readonly List<string> _lines;
    readonly TypeNames _names;

    public SurfaceWriter(MetadataReader reader, List<string> lines)
    {
        _r = reader;
        _lines = lines;
        _names = new TypeNames(reader);
    }

    public void Write()
    {
        _lines.Add("assembly " + _r.GetString(_r.GetAssemblyDefinition().Name));
        foreach (var handle in _r.TypeDefinitions)
        {
            if (!IsVisible(handle))
            {
                continue;
            }

            WriteType(handle);
        }
    }

    bool IsVisible(TypeDefinitionHandle handle)
    {
        var t = _r.GetTypeDefinition(handle);
        switch (t.Attributes & TypeAttributes.VisibilityMask)
        {
            case TypeAttributes.Public:
                return true;
            case TypeAttributes.NestedPublic:
            case TypeAttributes.NestedFamily:
            case TypeAttributes.NestedFamORAssem:
                return IsVisible(t.GetDeclaringType());
            default:
                return false;
        }
    }

    void WriteType(TypeDefinitionHandle handle)
    {
        var t = _r.GetTypeDefinition(handle);
        var name = _names.DefinitionName(handle);
        var baseName = t.BaseType.IsNil ? "none" : _names.EntityName(t.BaseType);
        string kind;
        if ((t.Attributes & TypeAttributes.Interface) != 0)
        {
            kind = "interface";
        }
        else
        {
            kind = baseName switch
            {
                "[System.Runtime]System.Enum" or "[System.Private.CoreLib]System.Enum" or "[mscorlib]System.Enum" => "enum",
                "[System.Runtime]System.ValueType" or "[System.Private.CoreLib]System.ValueType" or "[mscorlib]System.ValueType" => "struct",
                "[System.Runtime]System.MulticastDelegate" or "[System.Private.CoreLib]System.MulticastDelegate" or "[mscorlib]System.MulticastDelegate" => "delegate",
                _ => "class",
            };
        }

        var interfaces = t.GetInterfaceImplementations()
            .Select(i => _names.EntityName(_r.GetInterfaceImplementation(i).Interface))
            .OrderBy(s => s, StringComparer.Ordinal);
        var sb = new StringBuilder();
        sb.Append(name).Append("|type|").Append(kind);
        sb.Append(' ').Append((t.Attributes & TypeAttributes.VisibilityMask) is TypeAttributes.Public or TypeAttributes.NestedPublic ? "public" : "protected");
        if ((t.Attributes & TypeAttributes.Abstract) != 0) sb.Append(" abstract");
        if ((t.Attributes & TypeAttributes.Sealed) != 0) sb.Append(" sealed");
        sb.Append(" generics=").Append(GenericParameters(t.GetGenericParameters(), "!"));
        sb.Append(" base=").Append(baseName);
        sb.Append(" interfaces=[").Append(string.Join(",", interfaces)).Append(']');
        sb.Append(Obsolete(t.GetCustomAttributes()));
        _lines.Add(sb.ToString());

        foreach (var m in t.GetMethods()) WriteMethod(name, m);
        foreach (var f in t.GetFields()) WriteField(name, f);
        foreach (var p in t.GetProperties()) WriteProperty(name, p);
        foreach (var e in t.GetEvents()) WriteEvent(name, e);
    }

    static string? Visibility(MethodAttributes a) => (a & MethodAttributes.MemberAccessMask) switch
    {
        MethodAttributes.Public => "public",
        MethodAttributes.Family => "protected",
        MethodAttributes.FamORAssem => "protected-internal",
        _ => null,
    };

    static string? Visibility(FieldAttributes a) => (a & FieldAttributes.FieldAccessMask) switch
    {
        FieldAttributes.Public => "public",
        FieldAttributes.Family => "protected",
        FieldAttributes.FamORAssem => "protected-internal",
        _ => null,
    };

    void WriteMethod(string owner, MethodDefinitionHandle handle)
    {
        var m = _r.GetMethodDefinition(handle);
        var vis = Visibility(m.Attributes);
        if (vis is null)
        {
            return;
        }

        var sig = m.DecodeSignature(_names, null);
        var parameters = new string[sig.ParameterTypes.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            parameters[i] = sig.ParameterTypes[i];
        }

        foreach (var ph in m.GetParameters())
        {
            var p = _r.GetParameter(ph);
            if (p.SequenceNumber < 1 || p.SequenceNumber > parameters.Length)
            {
                continue;
            }

            var sb = new StringBuilder();
            if (HasAttribute(p.GetCustomAttributes(), "System", "ParamArrayAttribute")) sb.Append("params ");
            if ((p.Attributes & ParameterAttributes.Out) != 0) sb.Append("out ");
            if ((p.Attributes & ParameterAttributes.In) != 0) sb.Append("in ");
            if ((p.Attributes & ParameterAttributes.Optional) != 0) sb.Append("opt ");
            sb.Append(parameters[p.SequenceNumber - 1]).Append(' ').Append(_r.GetString(p.Name));
            if ((p.Attributes & ParameterAttributes.HasDefault) != 0)
            {
                sb.Append(" = ").Append(ConstantText(p.GetDefaultValue()));
            }

            parameters[p.SequenceNumber - 1] = sb.ToString();
        }

        var line = new StringBuilder();
        line.Append(owner).Append("|method|").Append(vis);
        if ((m.Attributes & MethodAttributes.Static) != 0) line.Append(" static");
        if ((m.Attributes & MethodAttributes.Abstract) != 0) line.Append(" abstract");
        if ((m.Attributes & MethodAttributes.Virtual) != 0) line.Append(" virtual");
        if ((m.Attributes & MethodAttributes.NewSlot) != 0) line.Append(" newslot");
        if ((m.Attributes & MethodAttributes.Final) != 0) line.Append(" final");
        line.Append(' ').Append(_r.GetString(m.Name));
        line.Append(GenericParameters(m.GetGenericParameters(), "!!"));
        line.Append('(').Append(string.Join(", ", parameters)).Append(") -> ").Append(sig.ReturnType);
        line.Append(Obsolete(m.GetCustomAttributes()));
        _lines.Add(line.ToString());
    }

    void WriteField(string owner, FieldDefinitionHandle handle)
    {
        var f = _r.GetFieldDefinition(handle);
        var vis = Visibility(f.Attributes);
        if (vis is null)
        {
            return;
        }

        var line = new StringBuilder();
        line.Append(owner).Append("|field|").Append(vis);
        if ((f.Attributes & FieldAttributes.Static) != 0) line.Append(" static");
        if ((f.Attributes & FieldAttributes.Literal) != 0) line.Append(" literal");
        if ((f.Attributes & FieldAttributes.InitOnly) != 0) line.Append(" initonly");
        line.Append(' ').Append(_r.GetString(f.Name)).Append(" : ").Append(f.DecodeSignature(_names, null));
        if ((f.Attributes & FieldAttributes.HasDefault) != 0)
        {
            line.Append(" = ").Append(ConstantText(f.GetDefaultValue()));
        }

        line.Append(Obsolete(f.GetCustomAttributes()));
        _lines.Add(line.ToString());
    }

    void WriteProperty(string owner, PropertyDefinitionHandle handle)
    {
        var p = _r.GetPropertyDefinition(handle);
        var accessors = p.GetAccessors();
        var getter = AccessorVisibility(accessors.Getter);
        var setter = AccessorVisibility(accessors.Setter);
        if (getter is null && setter is null)
        {
            return;
        }

        var sig = p.DecodeSignature(_names, null);
        var line = new StringBuilder();
        line.Append(owner).Append("|property|").Append(_r.GetString(p.Name));
        line.Append('(').Append(string.Join(", ", sig.ParameterTypes)).Append(") : ").Append(sig.ReturnType);
        line.Append(" get=").Append(getter ?? "none").Append(" set=").Append(setter ?? "none");
        line.Append(Obsolete(p.GetCustomAttributes()));
        _lines.Add(line.ToString());
    }

    void WriteEvent(string owner, EventDefinitionHandle handle)
    {
        var e = _r.GetEventDefinition(handle);
        var accessors = e.GetAccessors();
        var add = AccessorVisibility(accessors.Adder);
        var remove = AccessorVisibility(accessors.Remover);
        if (add is null && remove is null)
        {
            return;
        }

        var line = new StringBuilder();
        line.Append(owner).Append("|event|").Append(_r.GetString(e.Name)).Append(" : ").Append(_names.EntityName(e.Type));
        line.Append(" add=").Append(add ?? "none").Append(" remove=").Append(remove ?? "none");
        line.Append(Obsolete(e.GetCustomAttributes()));
        _lines.Add(line.ToString());
    }

    string? AccessorVisibility(MethodDefinitionHandle handle) =>
        handle.IsNil ? null : Visibility(_r.GetMethodDefinition(handle).Attributes);

    string GenericParameters(GenericParameterHandleCollection handles, string prefix)
    {
        if (handles.Count == 0)
        {
            return "<>";
        }

        var parts = new List<string>();
        foreach (var h in handles)
        {
            var gp = _r.GetGenericParameter(h);
            var sb = new StringBuilder();
            if ((gp.Attributes & GenericParameterAttributes.VarianceMask) == GenericParameterAttributes.Covariant) sb.Append("out ");
            if ((gp.Attributes & GenericParameterAttributes.VarianceMask) == GenericParameterAttributes.Contravariant) sb.Append("in ");
            sb.Append(prefix).Append(gp.Index);
            var constraints = new List<string>();
            if ((gp.Attributes & GenericParameterAttributes.ReferenceTypeConstraint) != 0) constraints.Add("class");
            if ((gp.Attributes & GenericParameterAttributes.NotNullableValueTypeConstraint) != 0) constraints.Add("struct");
            if ((gp.Attributes & GenericParameterAttributes.DefaultConstructorConstraint) != 0) constraints.Add("new()");
            var typed = gp.GetConstraints()
                .Select(c => _names.EntityName(_r.GetGenericParameterConstraint(c).Type))
                .OrderBy(s => s, StringComparer.Ordinal);
            constraints.AddRange(typed);
            if (constraints.Count > 0)
            {
                sb.Append(" where(").Append(string.Join(",", constraints)).Append(')');
            }

            parts.Add(sb.ToString());
        }

        return "<" + string.Join("; ", parts) + ">";
    }

    bool HasAttribute(CustomAttributeHandleCollection attributes, string ns, string name)
    {
        foreach (var h in attributes)
        {
            if (IsAttribute(_r.GetCustomAttribute(h).Constructor, ns, name))
            {
                return true;
            }
        }

        return false;
    }

    bool IsAttribute(EntityHandle ctor, string ns, string name)
    {
        EntityHandle owner;
        if (ctor.Kind == HandleKind.MemberReference)
        {
            owner = _r.GetMemberReference((MemberReferenceHandle)ctor).Parent;
        }
        else if (ctor.Kind == HandleKind.MethodDefinition)
        {
            owner = _r.GetMethodDefinition((MethodDefinitionHandle)ctor).GetDeclaringType();
        }
        else
        {
            return false;
        }

        if (owner.Kind == HandleKind.TypeReference)
        {
            var t = _r.GetTypeReference((TypeReferenceHandle)owner);
            return _r.GetString(t.Name) == name && _r.GetString(t.Namespace) == ns;
        }

        if (owner.Kind == HandleKind.TypeDefinition)
        {
            var t = _r.GetTypeDefinition((TypeDefinitionHandle)owner);
            return _r.GetString(t.Name) == name && _r.GetString(t.Namespace) == ns;
        }

        return false;
    }

    int ConstructorParameterCount(EntityHandle ctor)
    {
        if (ctor.Kind == HandleKind.MemberReference)
        {
            return _r.GetMemberReference((MemberReferenceHandle)ctor).DecodeMethodSignature(_names, null).ParameterTypes.Length;
        }

        return _r.GetMethodDefinition((MethodDefinitionHandle)ctor).DecodeSignature(_names, null).ParameterTypes.Length;
    }

    string Obsolete(CustomAttributeHandleCollection attributes)
    {
        foreach (var h in attributes)
        {
            var a = _r.GetCustomAttribute(h);
            if (!IsAttribute(a.Constructor, "System", "ObsoleteAttribute"))
            {
                continue;
            }

            var count = ConstructorParameterCount(a.Constructor);
            var br = _r.GetBlobReader(a.Value);
            if (br.ReadUInt16() != 1)
            {
                throw new InvalidDataException("bad custom attribute prolog");
            }

            string? message = null;
            var isError = false;
            if (count >= 1) message = br.ReadSerializedString();
            if (count >= 2) isError = br.ReadBoolean();
            var sb = new StringBuilder(" [Obsolete message=");
            sb.Append(message is null ? "null" : Quote(message)).Append(" error=").Append(isError ? "true" : "false");
            var named = br.ReadUInt16();
            for (var i = 0; i < named; i++)
            {
                br.ReadByte(); // field or property marker
                var typeCode = br.ReadByte();
                var propName = br.ReadSerializedString();
                if (typeCode == 0x0E) sb.Append(' ').Append(propName).Append('=').Append(Quote(br.ReadSerializedString() ?? "null"));
                else if (typeCode == 0x02) sb.Append(' ').Append(propName).Append('=').Append(br.ReadBoolean() ? "true" : "false");
                else throw new InvalidDataException("unsupported named argument type in Obsolete");
            }

            return sb.Append(']').ToString();
        }

        return string.Empty;
    }

    string ConstantText(ConstantHandle handle)
    {
        if (handle.IsNil)
        {
            return "none";
        }

        var c = _r.GetConstant(handle);
        var br = _r.GetBlobReader(c.Value);
        var inv = CultureInfo.InvariantCulture;
        return c.TypeCode switch
        {
            ConstantTypeCode.Boolean => br.ReadBoolean() ? "true" : "false",
            ConstantTypeCode.Char => "char:" + ((int)br.ReadChar()).ToString(inv),
            ConstantTypeCode.SByte => br.ReadSByte().ToString(inv),
            ConstantTypeCode.Byte => br.ReadByte().ToString(inv),
            ConstantTypeCode.Int16 => br.ReadInt16().ToString(inv),
            ConstantTypeCode.UInt16 => br.ReadUInt16().ToString(inv),
            ConstantTypeCode.Int32 => br.ReadInt32().ToString(inv),
            ConstantTypeCode.UInt32 => br.ReadUInt32().ToString(inv),
            ConstantTypeCode.Int64 => br.ReadInt64().ToString(inv),
            ConstantTypeCode.UInt64 => br.ReadUInt64().ToString(inv),
            ConstantTypeCode.Single => br.ReadSingle().ToString("R", inv),
            ConstantTypeCode.Double => br.ReadDouble().ToString("R", inv),
            ConstantTypeCode.String => Quote(br.ReadUTF16(br.RemainingBytes)),
            ConstantTypeCode.NullReference => "null",
            _ => throw new InvalidDataException("unsupported constant type " + c.TypeCode),
        };
    }

    static string Quote(string s)
    {
        var sb = new StringBuilder("\"");
        foreach (var ch in s)
        {
            switch (ch)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '|': sb.Append("\\u007c"); break;
                default:
                    if (ch < 0x20 || ch > 0x7e) sb.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                    else sb.Append(ch);
                    break;
            }
        }

        return sb.Append('"').ToString();
    }
}

sealed class TypeNames : ISignatureTypeProvider<string, object?>
{
    readonly MetadataReader _r;

    public TypeNames(MetadataReader reader) => _r = reader;

    public string DefinitionName(TypeDefinitionHandle handle)
    {
        var t = _r.GetTypeDefinition(handle);
        var name = _r.GetString(t.Name);
        var declaring = t.GetDeclaringType();
        if (!declaring.IsNil)
        {
            return DefinitionName(declaring) + "+" + name;
        }

        var ns = _r.GetString(t.Namespace);
        return ns.Length == 0 ? name : ns + "." + name;
    }

    string ReferenceName(TypeReferenceHandle handle)
    {
        var t = _r.GetTypeReference(handle);
        var name = _r.GetString(t.Name);
        if (t.ResolutionScope.Kind == HandleKind.TypeReference)
        {
            return ReferenceName((TypeReferenceHandle)t.ResolutionScope) + "+" + name;
        }

        var scope = t.ResolutionScope.Kind == HandleKind.AssemblyReference
            ? "[" + _r.GetString(_r.GetAssemblyReference((AssemblyReferenceHandle)t.ResolutionScope).Name) + "]"
            : string.Empty;
        var ns = _r.GetString(t.Namespace);
        return scope + (ns.Length == 0 ? name : ns + "." + name);
    }

    public string EntityName(EntityHandle handle) => handle.Kind switch
    {
        HandleKind.TypeDefinition => DefinitionName((TypeDefinitionHandle)handle),
        HandleKind.TypeReference => ReferenceName((TypeReferenceHandle)handle),
        HandleKind.TypeSpecification => _r.GetTypeSpecification((TypeSpecificationHandle)handle).DecodeSignature(this, null),
        _ => throw new InvalidDataException("unsupported type handle " + handle.Kind),
    };

    public string GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode switch
    {
        PrimitiveTypeCode.Void => "void",
        PrimitiveTypeCode.Boolean => "bool",
        PrimitiveTypeCode.Char => "char",
        PrimitiveTypeCode.SByte => "sbyte",
        PrimitiveTypeCode.Byte => "byte",
        PrimitiveTypeCode.Int16 => "short",
        PrimitiveTypeCode.UInt16 => "ushort",
        PrimitiveTypeCode.Int32 => "int",
        PrimitiveTypeCode.UInt32 => "uint",
        PrimitiveTypeCode.Int64 => "long",
        PrimitiveTypeCode.UInt64 => "ulong",
        PrimitiveTypeCode.Single => "float",
        PrimitiveTypeCode.Double => "double",
        PrimitiveTypeCode.IntPtr => "nint",
        PrimitiveTypeCode.UIntPtr => "nuint",
        PrimitiveTypeCode.Object => "object",
        PrimitiveTypeCode.String => "string",
        PrimitiveTypeCode.TypedReference => "typedref",
        _ => throw new InvalidDataException("unsupported primitive " + typeCode),
    };

    public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => DefinitionName(handle);

    public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => ReferenceName(handle);

    public string GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind) =>
        reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

    public string GetSZArrayType(string elementType) => elementType + "[]";

    public string GetArrayType(string elementType, ArrayShape shape) => elementType + "[" + new string(',', shape.Rank - 1) + "]";

    public string GetByReferenceType(string elementType) => elementType + "&";

    public string GetPointerType(string elementType) => elementType + "*";

    public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) =>
        genericType + "<" + string.Join(",", typeArguments) + ">";

    public string GetGenericTypeParameter(object? genericContext, int index) => "!" + index.ToString(CultureInfo.InvariantCulture);

    public string GetGenericMethodParameter(object? genericContext, int index) => "!!" + index.ToString(CultureInfo.InvariantCulture);

    public string GetFunctionPointerType(MethodSignature<string> signature) =>
        "fnptr(" + string.Join(",", signature.ParameterTypes) + ")->" + signature.ReturnType;

    public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) =>
        unmodifiedType + (isRequired ? " modreq(" : " modopt(") + modifier + ")";

    public string GetPinnedType(string elementType) => elementType + " pinned";
}
