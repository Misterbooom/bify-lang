#nullable enable
using System.Collections.Generic;
using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Core.Types.Data;

public readonly record struct EnumMember(string Name, int Value, bool IsPoison = false);

public class EnumType(string name, string fullName, LLVMTypeRef type, string moduleName) : BifyType(name, type)
{
    public string FullName { get; } = fullName;
    public string ModuleName { get; } = moduleName;
    public Dictionary<string, EnumMember> Members { get; } = new();
    public HashSet<EnumType> ParentErrors { get; } = new();
    public TypeFlags Flags { get; init; }
    public bool IsError { get; init; }

    public bool IsSubErrorOf(EnumType other)
    {
        if (!IsError || !other.IsError)
            return false;

        return FullName == other.FullName || other.ParentErrors.Contains(this);
    }
}
