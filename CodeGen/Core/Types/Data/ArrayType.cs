using System.Collections.Generic;
using BifyLang.CodeGen.Core.Context;
using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Core.Types.Data;

public class ArrayType(string name, LLVMTypeRef type) : ReferenceType(name, type)
{
    public static readonly int DataIndex = 3;
    public static LLVMTypeRef GenerateArrayStruct(CodeGenContext ctx, string name)
    {
        var pointerType = LLVMTypeRef.CreatePointer(ctx.Context.Int8Type, 0);

        var elementTypes = new List<LLVMTypeRef>
        {
            pointerType,
            ctx.Context.Int32Type,
            ctx.Context.Int32Type,
            pointerType, // data
            ctx.Context.Int32Type, // len

            ctx.Context.Int32Type, // cap
        };


        var structType = ctx.Context.CreateNamedStruct(name);
        structType.StructSetBody(elementTypes.ToArray(), false);
        return structType;
    }
}
