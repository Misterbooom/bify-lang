using System;
using System.Collections.Generic;
using BifyLang.Ast;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.CodeGen.Core.Types.Service;
using BifyLang.Exceptions;
using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Expressions;

public class LiteralGen
{
    public static TypedValue EmitInteger(CodeGenContext ctx, AstInteger node, BifyType? expectedType = null)
    {
        BifyType type = expectedType is { IsInteger: true } ? expectedType : BifyType.CreateI32(ctx);
        ulong rawValue = type.IsUnsignedInteger && node.Token.Value != null && ulong.TryParse(node.Token.Value, out var parsed)
            ? parsed
            : unchecked((ulong)Convert.ToInt64(node.Value));

        return new TypedValue(
            LLVMValueRef.CreateConstInt(type.Type, rawValue, type.IsSignedInteger),
            type
        );
    }

    public static TypedValue EmitFloat(CodeGenContext ctx, AstFloat node)
    {
        BifyType type = BifyType.CreateFloat(ctx);

        return new TypedValue(LLVMValueRef.CreateConstReal(type.Type, Convert.ToDouble(node.Value)), type);
    }

    public static TypedValue EmitBool(CodeGenContext ctx, AstBoolean node)
    {
        BifyType type = BifyType.CreateBool(ctx);

        return new TypedValue(LLVMValueRef.CreateConstInt(type.Type, (bool)node.Value ? 1UL : 0UL, false), type);
    }

    public static TypedValue EmitNull(CodeGenContext ctx, AstNull node)
    {
        BifyType type = BifyType.CreateNull(ctx);

        return new TypedValue(LLVMValueRef.CreateConstPointerNull(type.Type), type);
    }

    public static TypedValue EmitString(CodeGenContext ctx, string value, bool isChar = false)
    {
        if (isChar)
        {
            if (value.Length != 1)
            {
                ctx.Fail("invalid char",DiagnosticKind.TYPE);
            }

            return new TypedValue(LLVMValueRef.CreateConstInt(ctx.Context.Int8Type, (ulong)value[0], false),
                BifyType.CreateI8(ctx));
        }
        if (ctx.StringConstants.TryGetValue(value, out var ret))
        {
            return ret;
        }
        BifyType type = BifyType.CreatePointer(BifyType.CreateI8(ctx), ctx);
        var constStr = ctx.Context.GetConstString(value.AsSpan(), false);
        var globalVar = ctx.Module.AddGlobal(constStr.TypeOf, ".str");
        globalVar.Initializer = constStr;
        unsafe
        {
            LLVM.SetGlobalConstant(globalVar, 1);
        }
        globalVar.Linkage = LLVMLinkage.LLVMPrivateLinkage;
        var val = new TypedValue(globalVar, type);
        ctx.StringConstants[value] = val;
        return val;
    }
}
