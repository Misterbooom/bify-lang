#nullable enable
using System.Diagnostics.CodeAnalysis;
using BifyLang.Ast;
using BifyLang.CodeGen.Core.Class;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.Exceptions;
using BifyLang.Lexer;
using LLVMSharp;
using LLVMSharp.Interop;
using ArrayType = BifyLang.CodeGen.Core.Types.Data.ArrayType;
using PointerType = BifyLang.CodeGen.Core.Types.Data.PointerType;

namespace BifyLang.CodeGen.Core.Types.Service;

public static class TypeResolver
{
    public static BifyType Resolve(AstNode? typeNode, CodeGenContext ctx)
    {
        TryResolve(typeNode, ctx, strict: true, out var resolvedType);
        return resolvedType!;
    }

    public static bool TryResolve(
        AstNode? typeNode,
        CodeGenContext ctx,
        [NotNullWhen(true)] out BifyType? resolvedType) =>
        TryResolve(typeNode, ctx, strict: false, out resolvedType);

    private static bool TryResolve(
        AstNode? typeNode,
        CodeGenContext ctx,
        bool strict,
        [NotNullWhen(true)] out BifyType? resolvedType)
    {
        resolvedType = null;
        if (typeNode == null)
        {
            resolvedType = ctx.TypeRegistry.GetBifyType("void");
            return true;
        }

        return typeNode switch
        {
            AstIdentifier id => TryResolveIdentifier(id.Name, ctx.ModuleContext.Name, ctx, strict, id, out resolvedType),
            AstMemberAccess memberAccess => TryResolveMemberType(memberAccess, ctx, strict, out resolvedType),
            AstUnaryOperator { Token.Type: TokenType.POINTER } astUnaryOperator => TryResolvePointer(astUnaryOperator.Operand, ctx, strict, out resolvedType),
            AstIndexOperator indexOp => TryResolveArray(indexOp.TargetNode, ctx, strict, out resolvedType),
            _ => strict && ctx.Fail<bool>($"invalid type '{typeNode.Token.Value}'", DiagnosticKind.UNKNOWN, typeNode)
        };
    }

    public static bool TryResolveIdentifier(
        string idName,
        string moduleName,
        CodeGenContext ctx,
        [NotNullWhen(true)] out BifyType? resolvedType) =>
        TryResolveIdentifier(idName, moduleName, ctx, strict: false, node: null, out resolvedType);

    private static bool TryResolveIdentifier(
        string idName,
        string moduleName,
        CodeGenContext ctx,
        bool strict,
        AstNode? node,
        [NotNullWhen(true)] out BifyType? resolvedType)
    {
        resolvedType = null;
        if (ctx.TypeRegistry.TryGetType(idName, out var type))
        {
            resolvedType = type;
            return true;
        }

        string mangled = NameMangler.GenerateTypeName(moduleName, idName);
        if (ctx.TypeRegistry.TryGetType(mangled, out type))
        {
            if (IsPrivateType(type, ctx))
            {
                if (strict)
                    return ctx.Fail<bool>(
                        $"cannot access private type '{type.Name}' in module '{((ICompositeType)type).ModuleName}'",
                        DiagnosticKind.ATTRIBUTE,
                        node!);
                return false;
            }

            resolvedType = type;
            return true;
        }

        if (strict)
            return ctx.Fail<bool>($"unknown type '{idName}'", DiagnosticKind.NAME, node!);

        return false;
    }

    private static bool TryResolveMemberType(
        AstMemberAccess memberAccess,
        CodeGenContext ctx,
        bool strict,
        [NotNullWhen(true)] out BifyType? resolvedType)
    {
        resolvedType = null;
        if (memberAccess.Left is AstIdentifier modId && memberAccess.Right is AstIdentifier typeId)
        {
            string mangled = NameMangler.GenerateTypeName(modId.Name, typeId.Name);
            if (ctx.TypeRegistry.TryGetType(mangled, out var type))
            {
                if (IsPrivateType(type, ctx))
                {
                    if (strict)
                        return ctx.Fail<bool>(
                            $"cannot access private type '{type.Name}' in module '{((ICompositeType)type).ModuleName}'",
                            DiagnosticKind.ATTRIBUTE,
                            memberAccess);
                    return false;
                }

                resolvedType = type;
                return true;
            }

            if (strict)
                return ctx.Fail<bool>($"unknown type '{modId.Name}.{typeId.Name}'", DiagnosticKind.NAME,
                    memberAccess);

            return false;
        }

        if (strict)
            return ctx.Fail<bool>("invalid type expression", DiagnosticKind.UNKNOWN, memberAccess);

        return false;
    }

    public static bool TryResolveArray(
        AstNode targetNode,
        CodeGenContext ctx,
        [NotNullWhen(true)] out BifyType? resolvedType) =>
        TryResolveArray(targetNode, ctx, strict: false, out resolvedType);

    private static bool TryResolveArray(
        AstNode targetNode,
        CodeGenContext ctx,
        bool strict,
        [NotNullWhen(true)] out BifyType? resolvedType)
    {
        resolvedType = null;
        if (!TryResolve(targetNode, ctx, strict, out var targetType))
            return false;

        resolvedType = ArrayHelper.GetOrCreateArrayType(ctx, targetType);
        return true;
    }

    public static PointerType ResolvePointer(AstNode targetNode, CodeGenContext ctx)
    {
        var innerType = Resolve(targetNode, ctx);
        return GetOrCreatePointerType(innerType, ctx);
    }

    private static bool TryResolvePointer(
        AstNode targetNode,
        CodeGenContext ctx,
        bool strict,
        [NotNullWhen(true)] out BifyType? resolvedType)
    {
        resolvedType = null;
        if (!TryResolve(targetNode, ctx, strict, out var innerType))
            return false;

        resolvedType = GetOrCreatePointerType(innerType, ctx);
        return true;
    }

    private static PointerType GetOrCreatePointerType(BifyType innerType, CodeGenContext ctx)
    {
        string pointerName = $"{innerType.Name}*";

        if (ctx.TypeRegistry.TryGetType(pointerName, out var existing) && existing is PointerType existingPointer)
        {
            return existingPointer;
        }

        var pointerType = BifyType.CreatePointer(innerType, ctx);
        ctx.TypeRegistry.Register(pointerName, pointerType);
        return pointerType;
    }

    private static bool IsPrivateType(BifyType type, CodeGenContext ctx) =>
        type is ICompositeType compositeType &&
        !compositeType.Flags.HasFlag(TypeFlags.PUBLIC) &&
        ctx.ModuleContext.Name != compositeType.ModuleName;
}
