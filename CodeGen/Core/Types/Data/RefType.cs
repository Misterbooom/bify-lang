using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Core.Types.Data;

public class RefType(string name, BifyType innerType, LLVMTypeRef type, bool isConst):BifyType(name, LLVMTypeRef.CreatePointer(type, 0))
{
    public readonly BifyType InnerType = innerType;
    public readonly bool IsConst = isConst;
}
