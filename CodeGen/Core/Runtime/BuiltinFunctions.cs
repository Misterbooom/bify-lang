using System;
using System.Linq;
using System.Text;
using BifyLang.Ast;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Emitters;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.CodeGen.Core.Types.Service;
using BifyLang.CodeGen.Expressions;
using BifyLang.Exceptions;
using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Core.Runtime;

public static class BuiltinFunctions
{
    public static void DeclarePrintf(CodeGenContext ctx)
    {
        var intType = BifyType.CreateI32(ctx);
        var charPtrType = BifyType.CreatePointer(BifyType.CreateI8(ctx), ctx);

        var fnType = LLVMTypeRef.CreateFunction(
            intType.Type,
            [charPtrType.Type],
            IsVarArg: true);

        LLVMValueRef func = ctx.Module.GetNamedFunction("printf");
        if (func.Handle == IntPtr.Zero)
        {
            func = ctx.Module.AddFunction("printf", fnType);
        }

        if (!ctx.CurrentScope.TryLookup("printf", out _))
        {
            var callableType = new CallableType(
                name: "printf",
                fullName: "printf",
                parametersType: [new ParameterInfo("format", charPtrType, false, null)],
                returnType: intType,
                functionType: fnType);

            // ctx.CurrentScope.Define("printf", func, callableType);
        }
    }

    public static (LLVMValueRef Func, LLVMTypeRef Type) GetOrDeclareStrcmp(CodeGenContext ctx)
    {
        var charPtrType = BifyType.CreatePointer(BifyType.CreateI8(ctx), ctx).Type;
        var fnType =
            LLVMTypeRef.CreateFunction(BifyType.CreateI32(ctx).Type, [charPtrType, charPtrType], IsVarArg: false);
        var func = ctx.Module.GetNamedFunction("strcmp");
        if (func.Handle == IntPtr.Zero)
            func = ctx.Module.AddFunction("strcmp", fnType);

        return (func, fnType);
    }

    public static TypedValue HandleGetTag(CodeGenContext ctx, AstCall call)
    {
        if (call.Arguments.Length != 1)
            return ctx.Fail<TypedValue>("'__bify_get_tag' expects 1 argument", DiagnosticKind.TYPE, call);

        var arg = new ExpressionDispatcher(ctx).EmitExpression(call.Arguments[0]);
        if (arg.Type is not UnionType)
            return ctx.Fail<TypedValue>($"'__bify_get_tag' expects a union type, found '{arg.Type.Name}'",
                DiagnosticKind.TYPE, call.Arguments[0]);

        var tag = ctx.Builder.BuildExtractValue(arg.Value, 0, "tag");
        return new TypedValue(tag, BifyType.CreateI32(ctx));
    }

    public static TypedValue HandlePrint(CodeGenContext ctx, AstCall call, string name)
    {
        var rawArgs = ArgumentResolver.GetArguments(ctx, call.Arguments);
        StringBuilder sb = new();
        for (int i = 0; i < rawArgs.Count; i++)
        {
            var arg = rawArgs[i];
            if (arg.Value.Type.IsInteger && arg.Value.Type.IntegerBitWidth != 64)
            {
                if (arg.Value.Type.IsSignedInteger)
                {
                    sb.Append("%d");
                    rawArgs[i] = rawArgs[i] with
                    {
                        Value = TypeCaster.ImplicitCast(ctx, arg.Value, BifyType.CreateI32(ctx))
                    };
                }
                else
                {
                    sb.Append("%u");
                    rawArgs[i] = rawArgs[i] with
                    {
                        Value = TypeCaster.ImplicitCast(ctx, arg.Value, BifyType.CreateU32(ctx))
                    };
                }
            }
            else if (arg.Value.Type.Name is "float" or "double")
            {
                sb.Append("%f");
                rawArgs[i] = rawArgs[i] with
                {
                    Value = TypeCaster.ImplicitCast(ctx, arg.Value, BifyType.CreateDouble(ctx))
                };
            }
            else if (arg.Value.Type.Name == "bool")
            {
                var trueVal = LiteralGen.EmitString(ctx, "true");
                var falseVal = LiteralGen.EmitString(ctx, "false");
                sb.Append("%s");
                rawArgs[i] = rawArgs[i] with
                {
                    Value = new TypedValue(
                        ctx.Builder.BuildSelect(rawArgs[i].Value.Value, trueVal.Value, falseVal.Value, "bool_str"),
                        trueVal.Type)
                };
            }
            else if (arg.Value.Type.IntegerBitWidth == 64)
            {
                if (arg.Value.Type.IsSignedInteger)
                    sb.Append("%lld");
                else
                    sb.Append("%llu");
            }
            else if (arg.Value.Type.Name == "i8*")
            {
                sb.Append("%s");
            }
            else if (arg.Value.Type is ClassType cls && cls.Methods.TryGetValue("cstr", out var method) &&
                     method.Signature.ReturnType.Name == "i8*")
            {
                var ret = ctx.Builder.BuildCall2(method.Signature.Type, CallGen.ResolveMethodCallee(ctx,cls,arg.Value.Value, method), [arg.Value.Value], "toString".AsSpan());
                rawArgs[i] = rawArgs[i] with
                {
                    Value = new TypedValue(ret, BifyType.CreatePointer(BifyType.CreateI8(ctx), ctx)),
                };
                sb.Append("%s");
            }
            else if (arg.Value.Type is RefType or ReferenceType or PointerType)
            {
                sb.Append("%p");
            }
            else
            {
                ctx.Fail($"unexpected argument type in function {name} with type {arg.Value.Type.Name}",
                    DiagnosticKind.TYPE, call.Arguments[i]);
            }
        }

        if (name == "println")
        {
            sb.Append("\n");
        }

        var intType = BifyType.CreateI32(ctx);
        var charPtrType = BifyType.CreatePointer(BifyType.CreateI8(ctx), ctx);

        var fnType = LLVMTypeRef.CreateFunction(
            intType.Type,
            [charPtrType.Type],
            IsVarArg: true);
        var printf = ctx.Module.GetNamedFunction("printf");
        var valueRefs = rawArgs.Select(i => i.Value.Value).ToList();
        valueRefs.Insert(0, LiteralGen.EmitString(ctx, sb.ToString()).Value);
        var val = ctx.Builder.BuildCall2(fnType, printf, valueRefs.ToArray(), "printf".AsSpan());
        return new TypedValue(val, BifyType.CreateVoid(ctx));
    }
}
