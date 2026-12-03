// ApiDump.cs - public API surface dumper for the release preflight.
//
// .NET 10 file-based program, in-box System.Reflection.Metadata only (no #:package).
//   dotnet run .github/scripts/release/ApiDump.cs -- --out <path> <assembly> [<assembly> ...]
//
// Output (UTF-8, LF, written once, at the end, to the file named by --out; nothing is
// written to stdout, so build or SDK noise on stdout can never reach the dump): a format header, then one section "=== <index>" per
// argument (the index of the argument, never its path). Within a section the lines are
// sorted ordinally. The dump covers the public and protected surface: types, members,
// signatures, generic parameters and constraints, parameter defaults, [Obsolete]
// (message and error flag) and constant values (enum members, constants).
// Every reference-type position (returns, parameters, fields, properties, events, generic
// arguments, generic parameters and their constraints) carries its nullable annotation
// inline as a suffix: ^o oblivious, ^n not-annotated, ^a annotated. The annotation comes
// from NullableAttribute, else the member's NullableContextAttribute, else the enclosing
// types' contexts, else oblivious.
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

const string Usage = "usage: dotnet run ApiDump.cs -- --out <path> <assembly> [<assembly> ...]";
if (args.Length < 3 || args[0] != "--out" || args[1].Length == 0)
{
    Console.Error.WriteLine(Usage);
    return 2;
}

var outPath = args[1];
var assemblies = args[2..];

var output = new StringBuilder();
output.Append("# apidump-format ").Append(SurfaceDumper.DumpFormatVersion).Append('\n');
for (var i = 0; i < assemblies.Length; i++)
{
    output.Append("=== ").Append(i).Append('\n');
    try
    {
        foreach (var line in SurfaceDumper.Dump(assemblies[i]))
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
File.WriteAllBytes(outPath, bytes);

return 0;

static class SurfaceDumper
{
    public const int DumpFormatVersion = 2;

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
    byte _typeContext;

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
        _typeContext = TypeContext(handle);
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
        sb.Append(" generics=").Append(GenericParameters(t.GetGenericParameters(), "!", _typeContext));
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
        var context = ReadContext(m.GetCustomAttributes()) ?? _typeContext;
        var parameters = new string[sig.ParameterTypes.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            parameters[i] = sig.ParameterTypes[i].Render(new Annotations(null, context));
        }

        byte[]? returnFlags = null;
        foreach (var ph in m.GetParameters())
        {
            var p = _r.GetParameter(ph);
            if (p.SequenceNumber == 0)
            {
                returnFlags = ReadFlags(p.GetCustomAttributes());
                continue;
            }

            if (p.SequenceNumber > parameters.Length)
            {
                continue;
            }

            var sb = new StringBuilder();
            if (HasAttribute(p.GetCustomAttributes(), "System", "ParamArrayAttribute")) sb.Append("params ");
            if ((p.Attributes & ParameterAttributes.Out) != 0) sb.Append("out ");
            if ((p.Attributes & ParameterAttributes.In) != 0) sb.Append("in ");
            if ((p.Attributes & ParameterAttributes.Optional) != 0) sb.Append("opt ");
            sb.Append(sig.ParameterTypes[p.SequenceNumber - 1].Render(new Annotations(ReadFlags(p.GetCustomAttributes()), context)));
            sb.Append(' ').Append(_r.GetString(p.Name));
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
        line.Append(GenericParameters(m.GetGenericParameters(), "!!", context));
        line.Append('(').Append(string.Join(", ", parameters)).Append(") -> ").Append(sig.ReturnType.Render(new Annotations(returnFlags, context)));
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
        line.Append(' ').Append(_r.GetString(f.Name)).Append(" : ")
            .Append(f.DecodeSignature(_names, null).Render(new Annotations(ReadFlags(f.GetCustomAttributes()), _typeContext)));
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
        var accessor = !accessors.Getter.IsNil ? accessors.Getter : accessors.Setter;
        var accessorContext = accessor.IsNil ? null : ReadContext(_r.GetMethodDefinition(accessor).GetCustomAttributes());
        var parameterContext = accessorContext ?? _typeContext;
        var indexerParameters = new string[sig.ParameterTypes.Length];
        for (var i = 0; i < indexerParameters.Length; i++)
        {
            indexerParameters[i] = sig.ParameterTypes[i].Render(new Annotations(AccessorParameterFlags(accessor, i + 1), parameterContext));
        }

        var line = new StringBuilder();
        line.Append(owner).Append("|property|").Append(_r.GetString(p.Name));
        line.Append('(').Append(string.Join(", ", indexerParameters)).Append(") : ")
            .Append(sig.ReturnType.Render(new Annotations(ReadFlags(p.GetCustomAttributes()), _typeContext)));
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
        line.Append(owner).Append("|event|").Append(_r.GetString(e.Name)).Append(" : ")
            .Append(_names.EntityNode(e.Type).Render(new Annotations(ReadFlags(e.GetCustomAttributes()), _typeContext)));
        line.Append(" add=").Append(add ?? "none").Append(" remove=").Append(remove ?? "none");
        line.Append(Obsolete(e.GetCustomAttributes()));
        _lines.Add(line.ToString());
    }

    string? AccessorVisibility(MethodDefinitionHandle handle) =>
        handle.IsNil ? null : Visibility(_r.GetMethodDefinition(handle).Attributes);

    string GenericParameters(GenericParameterHandleCollection handles, string prefix, byte context)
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
            if ((gp.Attributes & GenericParameterAttributes.NotNullableValueTypeConstraint) == 0)
            {
                sb.Append('^').Append(new Annotations(ReadFlags(gp.GetCustomAttributes()), context).Next());
            }

            var constraints = new List<string>();
            if ((gp.Attributes & GenericParameterAttributes.ReferenceTypeConstraint) != 0) constraints.Add("class");
            if ((gp.Attributes & GenericParameterAttributes.NotNullableValueTypeConstraint) != 0) constraints.Add("struct");
            if ((gp.Attributes & GenericParameterAttributes.DefaultConstructorConstraint) != 0) constraints.Add("new()");
            var typed = gp.GetConstraints()
                .Select(c =>
                {
                    var constraint = _r.GetGenericParameterConstraint(c);
                    var node = _names.EntityNode(constraint.Type);
                    return (Plain: node.Text, Annotated: node.Render(new Annotations(ReadFlags(constraint.GetCustomAttributes()), context)));
                })
                .OrderBy(c => c.Plain, StringComparer.Ordinal)
                .ThenBy(c => c.Annotated, StringComparer.Ordinal)
                .Select(c => c.Annotated);
            constraints.AddRange(typed);
            if (constraints.Count > 0)
            {
                sb.Append(" where(").Append(string.Join(",", constraints)).Append(')');
            }

            parts.Add(sb.ToString());
        }

        return "<" + string.Join("; ", parts) + ">";
    }

    const string NullableNamespace = "System.Runtime.CompilerServices";

    byte TypeContext(TypeDefinitionHandle handle)
    {
        var t = _r.GetTypeDefinition(handle);
        var own = ReadContext(t.GetCustomAttributes());
        if (own is not null)
        {
            return own.Value;
        }

        var declaring = t.GetDeclaringType();
        return declaring.IsNil ? (byte)0 : TypeContext(declaring);
    }

    byte? ReadContext(CustomAttributeHandleCollection attributes)
    {
        foreach (var h in attributes)
        {
            var a = _r.GetCustomAttribute(h);
            if (!IsAttribute(a.Constructor, NullableNamespace, "NullableContextAttribute"))
            {
                continue;
            }

            var br = _r.GetBlobReader(a.Value);
            if (br.ReadUInt16() != 1)
            {
                throw new InvalidDataException("bad custom attribute prolog");
            }

            return br.ReadByte();
        }

        return null;
    }

    byte[]? ReadFlags(CustomAttributeHandleCollection attributes)
    {
        foreach (var h in attributes)
        {
            var a = _r.GetCustomAttribute(h);
            if (!IsAttribute(a.Constructor, NullableNamespace, "NullableAttribute"))
            {
                continue;
            }

            var br = _r.GetBlobReader(a.Value);
            if (br.ReadUInt16() != 1)
            {
                throw new InvalidDataException("bad custom attribute prolog");
            }

            if (!ConstructorTakesArray(a.Constructor))
            {
                return new[] { br.ReadByte() };
            }

            var count = br.ReadInt32();
            if (count < 0)
            {
                return null;
            }

            var flags = new byte[count];
            for (var i = 0; i < count; i++)
            {
                flags[i] = br.ReadByte();
            }

            return flags;
        }

        return null;
    }

    bool ConstructorTakesArray(EntityHandle ctor)
    {
        var parameters = ctor.Kind == HandleKind.MemberReference
            ? _r.GetMemberReference((MemberReferenceHandle)ctor).DecodeMethodSignature(_names, null).ParameterTypes
            : _r.GetMethodDefinition((MethodDefinitionHandle)ctor).DecodeSignature(_names, null).ParameterTypes;
        return parameters.Length == 1 && parameters[0].Text.EndsWith("[]", StringComparison.Ordinal);
    }

    byte[]? AccessorParameterFlags(MethodDefinitionHandle accessor, int sequence)
    {
        if (accessor.IsNil)
        {
            return null;
        }

        foreach (var ph in _r.GetMethodDefinition(accessor).GetParameters())
        {
            var p = _r.GetParameter(ph);
            if (p.SequenceNumber == sequence)
            {
                return ReadFlags(p.GetCustomAttributes());
            }
        }

        return null;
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

/// <summary>Position annotations of one signature, consumed in pre-order of the type tree.</summary>
sealed class Annotations
{
    readonly byte[]? _flags;
    readonly byte _context;
    int _next;

    public Annotations(byte[]? flags, byte context)
    {
        _flags = flags;
        _context = context;
    }

    public string Next()
    {
        var index = _next++;
        byte value;
        if (_flags is null) value = _context;
        else if (_flags.Length == 1) value = _flags[0];
        else value = index < _flags.Length ? _flags[index] : _context;
        return value switch
        {
            1 => "n",
            2 => "a",
            _ => "o",
        };
    }
}

/// <summary>A decoded signature type. Reference-type positions take one nullable flag, in pre-order.</summary>
sealed class TypeNode
{
    readonly TypeNode[] _children;
    readonly bool _showsMarker;
    readonly Func<string[], string>? _compose;

    TypeNode(string text, bool takesFlag, bool showsMarker, TypeNode[] children, Func<string[], string>? compose)
    {
        Text = text;
        TakesFlag = takesFlag;
        _showsMarker = showsMarker;
        _children = children;
        _compose = compose;
    }

    public string Text { get; }

    public bool TakesFlag { get; }

    public static TypeNode Leaf(string text, bool takesFlag) => new(text, takesFlag, takesFlag, [], null);

    /// <summary>A composite type. A generic value type consumes a flag byte (value 0) but shows no marker.</summary>
    public static TypeNode Of(bool takesFlag, TypeNode[] children, Func<string[], string> compose, bool? showsMarker = null) =>
        new(compose(children.Select(c => c.Text).ToArray()), takesFlag, showsMarker ?? takesFlag, children, compose);

    public string Render(Annotations annotations)
    {
        var marker = TakesFlag ? annotations.Next() : null;
        if (!_showsMarker)
        {
            marker = null;
        }

        var text = Text;
        if (_compose is not null)
        {
            var parts = new string[_children.Length];
            for (var i = 0; i < parts.Length; i++)
            {
                parts[i] = _children[i].Render(annotations);
            }

            text = _compose(parts);
        }

        return marker is null ? text : text + "^" + marker;
    }
}

sealed class TypeNames : ISignatureTypeProvider<TypeNode, object?>
{
    const byte ValueTypeKind = 0x11;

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

    public string EntityName(EntityHandle handle) => EntityNode(handle).Text;

    /// <summary>A type handle used outside a signature (constraint, event type, base). Class-or-interface handles take a flag.</summary>
    public TypeNode EntityNode(EntityHandle handle) => handle.Kind switch
    {
        HandleKind.TypeDefinition => TypeNode.Leaf(DefinitionName((TypeDefinitionHandle)handle), true),
        HandleKind.TypeReference => TypeNode.Leaf(ReferenceName((TypeReferenceHandle)handle), true),
        HandleKind.TypeSpecification => _r.GetTypeSpecification((TypeSpecificationHandle)handle).DecodeSignature(this, null),
        _ => throw new InvalidDataException("unsupported type handle " + handle.Kind),
    };

    public TypeNode GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode switch
    {
        PrimitiveTypeCode.Void => TypeNode.Leaf("void", false),
        PrimitiveTypeCode.Boolean => TypeNode.Leaf("bool", false),
        PrimitiveTypeCode.Char => TypeNode.Leaf("char", false),
        PrimitiveTypeCode.SByte => TypeNode.Leaf("sbyte", false),
        PrimitiveTypeCode.Byte => TypeNode.Leaf("byte", false),
        PrimitiveTypeCode.Int16 => TypeNode.Leaf("short", false),
        PrimitiveTypeCode.UInt16 => TypeNode.Leaf("ushort", false),
        PrimitiveTypeCode.Int32 => TypeNode.Leaf("int", false),
        PrimitiveTypeCode.UInt32 => TypeNode.Leaf("uint", false),
        PrimitiveTypeCode.Int64 => TypeNode.Leaf("long", false),
        PrimitiveTypeCode.UInt64 => TypeNode.Leaf("ulong", false),
        PrimitiveTypeCode.Single => TypeNode.Leaf("float", false),
        PrimitiveTypeCode.Double => TypeNode.Leaf("double", false),
        PrimitiveTypeCode.IntPtr => TypeNode.Leaf("nint", false),
        PrimitiveTypeCode.UIntPtr => TypeNode.Leaf("nuint", false),
        PrimitiveTypeCode.Object => TypeNode.Leaf("object", true),
        PrimitiveTypeCode.String => TypeNode.Leaf("string", true),
        PrimitiveTypeCode.TypedReference => TypeNode.Leaf("typedref", false),
        _ => throw new InvalidDataException("unsupported primitive " + typeCode),
    };

    public TypeNode GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) =>
        TypeNode.Leaf(DefinitionName(handle), rawTypeKind != ValueTypeKind);

    public TypeNode GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) =>
        TypeNode.Leaf(ReferenceName(handle), rawTypeKind != ValueTypeKind);

    public TypeNode GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind) =>
        reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

    public TypeNode GetSZArrayType(TypeNode elementType) =>
        TypeNode.Of(true, [elementType], p => p[0] + "[]");

    public TypeNode GetArrayType(TypeNode elementType, ArrayShape shape) =>
        TypeNode.Of(true, [elementType], p => p[0] + "[" + new string(',', shape.Rank - 1) + "]");

    public TypeNode GetByReferenceType(TypeNode elementType) =>
        TypeNode.Of(false, [elementType], p => p[0] + "&");

    public TypeNode GetPointerType(TypeNode elementType) =>
        TypeNode.Of(false, [elementType], p => p[0] + "*");

    /// <summary>A System.Nullable`1 instantiation consumes no flag byte: it is represented by its type argument alone.</summary>
    static bool IsNullableValueType(string text)
    {
        var name = text.StartsWith('[') ? text[(text.IndexOf(']') + 1)..] : text;
        return name == "System.Nullable`1";
    }

    public TypeNode GetGenericInstantiation(TypeNode genericType, ImmutableArray<TypeNode> typeArguments) =>
        IsNullableValueType(genericType.Text)
            ? TypeNode.Of(false, typeArguments.ToArray(), p => genericType.Text + "<" + string.Join(",", p) + ">")
            : TypeNode.Of(true, typeArguments.ToArray(), p => genericType.Text + "<" + string.Join(",", p) + ">", genericType.TakesFlag);

    public TypeNode GetGenericTypeParameter(object? genericContext, int index) =>
        TypeNode.Leaf("!" + index.ToString(CultureInfo.InvariantCulture), true);

    public TypeNode GetGenericMethodParameter(object? genericContext, int index) =>
        TypeNode.Leaf("!!" + index.ToString(CultureInfo.InvariantCulture), true);

    public TypeNode GetFunctionPointerType(MethodSignature<TypeNode> signature) =>
        TypeNode.Of(false, [signature.ReturnType, .. signature.ParameterTypes], p => "fnptr(" + string.Join(",", p.Skip(1)) + ")->" + p[0]);

    public TypeNode GetModifiedType(TypeNode modifier, TypeNode unmodifiedType, bool isRequired) =>
        TypeNode.Of(false, [unmodifiedType], p => p[0] + (isRequired ? " modreq(" : " modopt(") + modifier.Text + ")");

    public TypeNode GetPinnedType(TypeNode elementType) =>
        TypeNode.Of(false, [elementType], p => p[0] + " pinned");
}
