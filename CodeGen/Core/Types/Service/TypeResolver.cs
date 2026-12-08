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
        if (TryResolve(typeNode, ctx, out var resolvedType))
        {
            return resolvedType;
        }

        return typeNode switch
        {
            AstIdentifier id => FailIdentifier(id, ctx),
            AstMemberAccess memberAccess => FailMemberType(memberAccess, ctx),
            _ => ctx.Fail<BifyType>($"invalid type '{typeNode?.Token.Value}'", DiagnosticKind.UNKNOWN, typeNode!)
        };
    }

    public static bool TryResolve(
        AstNode? typeNode,
        CodeGenContext ctx,
        [NotNullWhen(true)] out BifyType? resolvedType)
    {
        if (typeNode == null)
        {
            resolvedType = ctx.TypeRegistry.GetBifyType("void");
            return true;
        }

        return typeNode switch
        {
            AstIdentifier id => TryResolveIdentifier(id.Name, ctx.ModuleContext.Name, ctx, out resolvedType),
            AstMemberAccess memberAccess => TryResolveMemberType(memberAccess, ctx, out resolvedType),
            AstUnaryOperator {Token.Type:TokenType.POINTER} astUnaryOperator => TryResolvePointer(astUnaryOperator.Operand, ctx, out resolvedType),
            AstIndexOperator indexOp => TryResolveArray(indexOp.TargetNode, ctx, out resolvedType),
            _ => FailTryResolve(out resolvedType)
        };
    }

    public static bool TryResolveIdentifier(
        string idName,
        string moduleName,
        CodeGenContext ctx,
        [NotNullWhen(true)] out BifyType? resolvedType)
    {
        if (ctx.TypeRegistry.TryGetType(idName, out var type))
        {
            resolvedType = type;
            return true;
        }

        if (ctx.TypeRegistry.TryGetType(NameMangler.GenerateTypeName(moduleName, idName), out type)
            && !IsPrivateType(type, ctx))
        {
            resolvedType = type;
            return true;
        }

        resolvedType = null;
        return false;
    }

    private static bool TryResolveMemberType(
        AstMemberAccess memberAccess,
        CodeGenContext ctx,
        [NotNullWhen(true)] out BifyType? resolvedType)
    {
        if (memberAccess.Left is AstIdentifier modId && memberAccess.Right is AstIdentifier typeId)
        {
            string mangled = NameMangler.GenerateTypeName(modId.Name, typeId.Name);
            if (ctx.TypeRegistry.TryGetType(mangled, out var type) && !IsPrivateType(type, ctx))
            {
                resolvedType = type;
                return true;
            }
        }

        resolvedType = null;
        return false;
    }

    public static bool TryResolveArray(
        AstNode targetNode,
        CodeGenContext ctx,
        [NotNullWhen(true)] out BifyType? resolvedType)
    {


        if (TryResolve(targetNode, ctx, out var targetType))
        {
            resolvedType = ArrayHelper.GetOrCreateArrayType(ctx, targetType);
            return true;
        }
        BifyDebug.Log("Dint resolved");
        resolvedType = null;
        return false;
    }

    private static BifyType FailIdentifier(AstIdentifier id, CodeGenContext ctx)
    {
        BifyDebug.Log(ctx.TypeRegistry.ToString());
        string mangled = NameMangler.GenerateTypeName(ctx.ModuleContext.Name, id.Name);

        if (ctx.TypeRegistry.TryGetType(mangled, out var type) && IsPrivateType(type, ctx))
        {
            return ctx.Fail<BifyType>(
                $"cannot access private type '{type.Name}' in module '{((ICompositeType)type).ModuleName}'",
                DiagnosticKind.ATTRIBUTE,
                id);
        }

        BifyDebug.Log(mangled);
        return ctx.Fail<BifyType>($"unknown type '{id.Name}'", DiagnosticKind.NAME, id);
    }

    private static BifyType FailMemberType(AstMemberAccess memberAccess, CodeGenContext ctx)
    {
        if (memberAccess.Left is AstIdentifier modId && memberAccess.Right is AstIdentifier typeId)
        {
            string mangled = NameMangler.GenerateTypeName(modId.Name, typeId.Name);
            if (ctx.TypeRegistry.TryGetType(mangled, out var type) && IsPrivateType(type, ctx))
            {
                return ctx.Fail<BifyType>(
                    $"cannot access private type '{type.Name}' in module '{((ICompositeType)type).ModuleName}'",
                    DiagnosticKind.ATTRIBUTE,
                    memberAccess);
            }

            return ctx.Fail<BifyType>($"unknown type '{modId.Name}.{typeId.Name}'", DiagnosticKind.NAME,
                memberAccess);
        }

        return ctx.Fail<BifyType>("invalid type expression", DiagnosticKind.UNKNOWN, memberAccess);
    }
    public static PointerType ResolvePointer(AstNode targetNode, CodeGenContext ctx)
    {
        var innerType = Resolve(targetNode, ctx);
        return GetOrCreatePointerType(innerType, ctx);
    }

    private static bool TryResolvePointer(
        AstNode targetNode,
        CodeGenContext ctx,
        [NotNullWhen(true)] out BifyType? resolvedType)
    {

        if (TryResolve(targetNode, ctx, out var innerType))
        {
            resolvedType = GetOrCreatePointerType(innerType, ctx);
            return true;
        }

        resolvedType = null;
        return false;
    }

    private static PointerType GetOrCreatePointerType(BifyType innerType, CodeGenContext ctx)
    {
        string pointerName = $"{innerType.Name}*";

        if (ctx.TypeRegistry.TryGetType(pointerName, out var existing) && existing is PointerType existingPointer)
        {
            return existingPointer;
        }

        var pointerType = BifyType.CreatePointer(innerType, ctx);
        ctx.TypeRegistry.Register(pointerName,  pointerType);
        return pointerType;
    }
    private static bool FailTryResolve(out BifyType? resolvedType)
    {
        resolvedType = null;
        return false;
    }

    private static bool IsPrivateType(BifyType type, CodeGenContext ctx) =>
        type is ICompositeType compositeType &&
        !compositeType.Flags.HasFlag(TypeFlags.PUBLIC) &&
        ctx.ModuleContext.Name != compositeType.ModuleName;
}
