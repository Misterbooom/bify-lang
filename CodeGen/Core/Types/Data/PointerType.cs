using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Core.Types.Data;

public class RawPointerType(BifyType type, LLVMTypeRef pointerType):PointerType("ptr",pointerType, type)
{
}

public class PointerType(string name, LLVMTypeRef pointerType, BifyType innerType)
    : BifyType(name, pointerType)
{
    public readonly BifyType InnerType = innerType;
}
