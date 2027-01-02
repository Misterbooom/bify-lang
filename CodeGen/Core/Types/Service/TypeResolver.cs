#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Dynamic;
using System.Linq;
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
using StructType = BifyLang.CodeGen.Core.Types.Data.StructType;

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
            AstIdentifier id => TryResolveIdentifier(id.Name, ctx.ModuleContext.Name, ctx, strict, id,
                out resolvedType),
            AstMemberAccess memberAccess => TryResolveMemberType(memberAccess, ctx, strict, out resolvedType),
            AstUnaryOperator { Token.Type: TokenType.POINTER } astUnaryOperator => TryResolvePointer(
                astUnaryOperator.Operand, ctx, strict, out resolvedType),
            AstIndexOperator indexOp => TryResolveArray(indexOp.TargetNode, ctx, strict, out resolvedType),
            AstUnionType union => TryResolveUnion(union, ctx, strict, out resolvedType),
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
            if (type.IsPoison)
            {
                if (strict)
                    return ctx.AbortPoison<bool>();
                return false;
            }

            resolvedType = type;
            return true;
        }

        string mangled = NameMangler.GenerateTypeName(moduleName, idName);
        if (ctx.TypeRegistry.TryGetType(mangled, out type))
        {
            if (type.IsPoison)
            {
                if (strict)
                    return ctx.AbortPoison<bool>();
                return false;
            }

            if (IsPrivateType(type, ctx))
            {
                if (strict)
                    return ctx.Fail<bool>(
                        $"cannot access private type '{type.Name}' in module '{GetTypeModuleName(type)}'",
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
                if (type.IsPoison)
                {
                    if (strict)
                        return ctx.AbortPoison<bool>();
                    return false;
                }

                if (IsPrivateType(type, ctx))
                {
                    if (strict)
                        return ctx.Fail<bool>(
                            $"cannot access private type '{type.Name}' in module '{GetTypeModuleName(type)}'",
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

    private static bool TryResolveUnion(AstUnionType unionType, CodeGenContext ctx, bool strict,
        [NotNullWhen(true)] out BifyType? resolvedType)
    {
        resolvedType = null;
        List<BifyType> types = [];
        var flat = FlatUnion(unionType, ctx);
        for (int i = 0; i < flat.Count; i++)
        {
            if (!TryResolve(flat[i], ctx, strict, out resolvedType))
            {
                return false;
            }

            types.Add(resolvedType);
        }

        int GetRank(BifyType type)
        {
           return type switch
           {
               ClassType => 0,
               EnumType { IsError: true } => 2,
               _ => 1
           };

        }
        types.Sort((a, b) =>
        {
            int rankA = GetRank(a);
            int rankB = GetRank(b);
            if (rankA != rankB)
                return rankA.CompareTo(rankB);
            return string.Compare(a.Name, b.Name, StringComparison.Ordinal);
        });
        var duplicates = types
            .GroupBy(x => x)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToArray();
        if (duplicates.Length != 0 && strict)
        {
            var names = $"'{string.Join("', '", duplicates.Select(d => d.Name))}'";
            return ctx.Fail<bool>($"duplicated {(duplicates.Length == 1 ? "type" : "types:")} {names}",
                DiagnosticKind.TYPE, unionType);
        }

        if (!CheckForInheritanceOverlap(ctx, types.ToArray(), unionType, strict))
        {
            return false;
         }

        var (name, type) = CreateUnion(ctx, types);
        resolvedType = type;
        return true;
    }

    public static (string name, UnionType type) CreateUnion(CodeGenContext ctx, List<BifyType> types)
    {
        ulong maxAlign = 0;
        ulong maxSize = 0;
        for (int i = 0; i < types.Count; i++)
        {
            ulong align = GetAlign(ctx, types[i]);
            ulong size = ctx.GetAbiSize(types[i].Type);
            if (align > maxAlign)
                maxAlign = align;
            if (size > maxSize)
                maxSize = size;
        }

        var name = "union_" + string.Join("_", types.Select(t => t.Name));
        if (ctx.TypeRegistry.TryGetType(name, out var t))
        {
            return (name,(UnionType) t);
        }

        var structType = ctx.Context.CreateNamedStruct(name);
        LLVMTypeRef alignType;
        switch (maxAlign)
        {
            case 1:
                alignType = ctx.Context.Int8Type;
                break;
            case 2:
                alignType = ctx.Context.Int16Type;
                break;
            case 4:
                alignType = ctx.Context.Int32Type;
                break;
            case 8:
                alignType = ctx.Context.Int64Type;
                break;
            default:
                throw new InvalidOperationException($"unsupported alignment {maxAlign}");
        }

        var count = (maxSize + maxAlign - 1) / maxAlign;
        structType.StructSetBody([ctx.Context.Int32Type, LLVMTypeRef.CreateArray(alignType, (uint)count)], false);
        var type = new UnionType(name, structType, types.ToArray(), maxSize, maxAlign);
        ctx.TypeRegistry.Register(name, type);
        return (name, type);
    }

    private static List<AstNode> FlatUnion(AstUnionType unionType, CodeGenContext ctx)
    {
        List<AstNode> res = [];
        foreach (var typeNode in unionType.Types)
        {
            if (typeNode is AstUnionType astUnion)
            {
                res.AddRange(FlatUnion(astUnion, ctx));
            }
            else
            {
                res.Add(typeNode);
            }
        }

        return res;
    }

    private static bool CheckForInheritanceOverlap(CodeGenContext ctx, BifyType[] types, AstNode fallBackNode,
        bool strict)
    {
        for (var i = 0; i < types.Length; i++)
        {
            for (var j = i + 1; j < types.Length; j++)
            {
                var isSub = (types[i], types[j]) switch
                {
                    (ClassType a, ClassType b) => a.IsSubclassOf(b) || b.IsSubclassOf(a),
                    (EnumType { IsError: true } errA, EnumType { IsError: true } errB)
                        => errA.IsSubErrorOf(errB) || errB.IsSubErrorOf(errA),
                    _ => false
                };

                if (isSub)
                {
                    if (strict)
                        ctx.Fail($"overlapping union types '{types[i].Name}' and '{types[j].Name}'", DiagnosticKind.TYPE,
                            fallBackNode);
                    else
                        return false;
                }
            }
        }

        return true;
    }

    private static ulong GetAlign(CodeGenContext ctx, BifyType type)
    {
        if (type is StructType structType)
        {
            return structType.Fields.Max(i => GetAlign(ctx, i.Value.Type));
        }

        if (type is UnionType unionType)
        {
            return ulong.Max(4, unionType.InnerTypes.Max(i => GetAlign(ctx, i)));
        }

        if (type is ArrayType arrayType)
        {
            return ctx.GetAbiSize(arrayType.ItemType.Type);
        }

        return ctx.GetAbiSize(type.Type);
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
        (type is ICompositeType compositeType &&
         !compositeType.Flags.HasFlag(TypeFlags.PUBLIC) &&
         ctx.ModuleContext.Name != compositeType.ModuleName) ||
        (type is EnumType enumType &&
         !enumType.Flags.HasFlag(TypeFlags.PUBLIC) &&
         ctx.ModuleContext.Name != enumType.ModuleName);

    private static string GetTypeModuleName(BifyType type) => type switch
    {
        ICompositeType compositeType => compositeType.ModuleName,
        EnumType enumType => enumType.ModuleName,
        _ => ""
    };
}
