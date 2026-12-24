#nullable enable
using System;
using BifyLang.Ast;
using BifyLang.CodeGen.Core;
using BifyLang.CodeGen.Core.Class;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.CodeGen.Core.Types.Service;
using BifyLang.Exceptions;
using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Expressions;

public static class IdentifierGen
{
    public static TypedValue EmitIdentifier(CodeGenContext ctx, AstIdentifier identifier)
    {
        return identifier.Name switch
        {
            "true"  => LiteralGen.EmitBool(ctx, new AstBoolean(identifier.Token, true)),
            "false" => LiteralGen.EmitBool(ctx, new AstBoolean(identifier.Token, false)),
            "__LINE__" =>new TypedValue(LLVMValueRef.CreateConstInt(ctx.Context.Int32Type, (ulong)identifier.LineNumber, false), BifyType.CreateI32((ctx))),
            "null"  => LiteralGen.EmitNull(ctx, new AstNull(identifier.Token)),
            _ => ResolveAndLoad(ctx, identifier)
        };
    }

    private static TypedValue ResolveAndLoad(CodeGenContext ctx, AstIdentifier identifier)
    {
        string name = identifier.Name;
        if (ctx.CurrentScope.TryLookup(name, out var symbol))
        {
            if (symbol.IsPoison)
                return ctx.AbortPoison<TypedValue>();

            return LoadSymbol(ctx, symbol);
        }

        if (MemberResolver.TryResolveThisField(ctx, name, out var fieldPtr, out var field))
        {
            if (field.Type is UnionType)
                return new TypedValue(fieldPtr, field.Type, field.IsWeak);

            var loaded = ctx.Builder.BuildLoad2(field.Type.Type, fieldPtr, field.Name);
            return new TypedValue(loaded, field.Type, field.IsWeak);
        }

        if (ctx.ModulesMap.TryGetValue(name, out var moduleType))
        {
            return new TypedValue(default, moduleType);
        }

        if (TypeResolver.TryResolve(identifier, ctx, out var type) && type is ICompositeType compType)
        {
            return new TypedValue(default, new WrappedCompositeType(compType));
        }

        return ctx.Fail<TypedValue>($"undeclared identifier '{name}'", DiagnosticKind.NAME, identifier);
    }

    private static TypedValue LoadSymbol(CodeGenContext ctx, Symbol symbol)
    {
        if (symbol.Type.Type.Kind == LLVMTypeKind.LLVMFunctionTypeKind || symbol.Type is UnionType unionType)
        {
            return new TypedValue(symbol.Pointer, symbol.Type);
        }
        BifyType? innerType = null;
        var loadRef = symbol.Pointer;
        if (symbol.Type is RefType refType)
        {
            innerType = refType.InnerType;
            loadRef = ctx.Builder.BuildLoad2(refType.Type, symbol.Pointer, refType.Name);
        }
        var loaded = ctx.Builder.BuildLoad2(innerType?.Type ?? symbol.Type.Type, loadRef, $"load_{symbol.Name}".AsSpan());
        return new TypedValue(loaded, innerType ?? symbol.Type, symbol.IsWeak);
    }
}
