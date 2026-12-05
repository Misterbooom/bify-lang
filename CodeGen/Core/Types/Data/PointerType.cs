using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Core.Types.Data;

public class RawPointerType():BifyType("ptr", LLVMTypeRef.CreatePointer(LLVMTypeRef.Int64, 0) )
{

}
