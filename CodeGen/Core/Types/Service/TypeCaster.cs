#nullable enable
using System.Collections.Generic;
using System.Linq;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.Exceptions;
using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Core.Types.Service;

public static class TypeCaster
{
    public static bool CanImplicitCast(BifyType from, BifyType to)
    {
        if (from is UnionType fromUnion && to is UnionType toUnion)
        {
            return fromUnion.Name == toUnion.Name ||
                   fromUnion.InnerTypes.All(t => toUnion.InnerTypes.Any(u => CanImplicitCast(t, u)));
        }

        if (to is UnionType unionType)
        {
            return unionType.InnerTypes.Any(i => CanImplicitCast(from, i));
        }

        if (from is ClassType fromClass && to is ClassType toClass)
            return fromClass.IsSubclassOf(toClass);
        if (from is StructType fromStruct && to is StructType toStruct)
        {
            return fromStruct.FullName == toStruct.FullName;
        }

        if (from is EnumType fromEnum && to is EnumType toEnum)
            return fromEnum.FullName == toEnum.FullName || fromEnum.IsSubErrorOf(toEnum);


        if (from is RefType fromRef && to is RefType toRef)
        {
            if (fromRef.InnerType is EnumType fromRefEnum && toRef.InnerType is EnumType toRefEnum)
                return fromRefEnum.FullName == toRefEnum.FullName;
            if (fromRef.InnerType is EnumType || toRef.InnerType is EnumType)
                return false;
            return fromRef.InnerType.Name == toRef.InnerType.Name;
        }

        if (from is RefType refType && to is PointerType targetPtr && targetPtr is not RawPointerType)
        {
            return refType.InnerType is StructType fromStructInner
                   && targetPtr.InnerType is StructType toStructInner
                   && fromStructInner.FullName == toStructInner.FullName;
        }

        if (from.Name == to.Name)
            return true;

        if (from.IsInteger && to.IsInteger)
            return CanImplicitCastInteger(from, to);

        if (from.IsInteger && to.Name is "float" or "double")
            return true;

        if (from.Name == "float" && to.Name == "double")
            return true;

        if (from.Name == "bool" && to.IsInteger)
            return true;

        if (from.IsInteger && to.Name == "bool")
            return true;

        if (from.Name == "null" && to.Type.Kind == LLVMTypeKind.LLVMPointerTypeKind)
            return true;
        if (from is PointerType ptr && to is PointerType tgtPtr)
        {
            if (ptr.InnerType is ICompositeType composite && tgtPtr.InnerType is ICompositeType targetComposite)
            {
                return composite.FullName == targetComposite.FullName;
            }

            if (ptr.InnerType is EnumType ptrEnum && tgtPtr.InnerType is EnumType tgtPtrEnum)
            {
                return ptrEnum.FullName == tgtPtrEnum.FullName;
            }

            if (ptr.InnerType is EnumType || tgtPtr.InnerType is EnumType)
            {
                return false;
            }

            if (ptr.InnerType.Name == tgtPtr.InnerType.Name)
            {
                return true;
            }

            return false;
        }

        return false;
    }

    private static bool CanImplicitCastInteger(BifyType from, BifyType to)
    {
        if (from.IsSignedInteger && to.IsSignedInteger)
            return from.IntegerBitWidth <= to.IntegerBitWidth;

        if (from.IsUnsignedInteger && to.IsUnsignedInteger)
            return from.IntegerBitWidth <= to.IntegerBitWidth;

        if (from.IsUnsignedInteger && to.IsSignedInteger)
            return from.IntegerBitWidth < to.IntegerBitWidth;

        return false;
    }

    public static TypedValue ImplicitCast(CodeGenContext ctx, TypedValue value, BifyType targetType)
    {
        if (targetType is UnionType unionType)
        {
            if (value.Type is UnionType valUnion)
            {
                if (valUnion.Name == targetType.Name)
                    return value;

                if (valUnion.InnerTypes.All(t => unionType.InnerTypes.Any(u => CanImplicitCast(t, u))))
                {
                    bool wasTemp = ctx.HeapControl.ConsumeTemp(value.Value);
                    BifyDebug.Log($"Value of {valUnion.Name}: {value.Value}");
                    var tag = ctx.Builder.BuildExtractValue(value.Value, 0, "tag");
                    var payload = ctx.Builder.BuildExtractValue(value.Value, 1, "payload");
                    var tagMap = valUnion.InnerTypes
                        .Where(i => i is not EnumType { IsError: true })
                        .ToDictionary(
                            i => valUnion.TypeToTag(i),
                            i =>
                            {
                                int exact = unionType.TypeToTag(i);
                                return exact != -1
                                    ? exact
                                    : unionType.TypeToTag(unionType.InnerTypes.First(u => CanImplicitCast(i, u)));
                            });
                    var mapped = MapTagSwitch(ctx, tag, tagMap);
                    var alloc = ctx.BuildEntryAlloca(targetType.Type, "mapUnion");
                    unionType.Clone(ctx, alloc, payload, mapped);
                    var newUnion = ctx.Builder.BuildLoad2(targetType.Type, alloc, "loadUnion");
                    var widened = new TypedValue(newUnion, unionType);
                    if (wasTemp && unionType.HasArc)
                        ctx.HeapControl.TrackTemp(widened);
                    return widened;
                }
            }

            if (value.Type.Name == "null" &&
                unionType.InnerTypes.Count(i => i.Type.Kind == LLVMTypeKind.LLVMPointerTypeKind) > 1)
            {
                return ctx.Fail<TypedValue>("ambiguous null assignment", DiagnosticKind.TYPE);
            }

            if (value.Type.Name == "void")
            {
                if (unionType.InnerTypes.All(i => i.Name != "void"))
                {
                    return ctx.Fail<TypedValue>($"cannot return void via union {unionType.Name}", DiagnosticKind.TYPE);
                }

                return new TypedValue(LLVMValueRef.CreateConstInt(ctx.Context.Int1Type, 0), value.Type);
            }

            for (var i = 0; i < unionType.InnerTypes.Length; i++)
            {
                if (CanImplicitCast(value.Type, unionType.InnerTypes[i]))
                {
                    return ImplicitCast(ctx, value, unionType.InnerTypes[i]);
                }
            }
        }

        if (value.Type is ClassType valClass && targetType is ClassType tgtClass)
        {
            if (valClass.IsSubclassOf(tgtClass))
                return new TypedValue(value.Value, targetType, value.IsWeak);

            return ctx.Fail<TypedValue>($"cannot convert '{valClass.Name}' to '{tgtClass.Name}'",
                DiagnosticKind.TYPE);
        }

        if (value.Type is EnumType valEnum && targetType is EnumType targetEnum)
        {
            if (valEnum.FullName == targetEnum.FullName)
                return value;
            if (valEnum.IsSubErrorOf(targetEnum))
                return new TypedValue(value.Value, targetEnum);

            return ctx.Fail<TypedValue>($"cannot convert '{valEnum.Name}' to '{targetEnum.Name}'",
                DiagnosticKind.TYPE);
        }

        if (value.Type is EnumType { IsError: true } && targetType is { IntegerBitWidth: >= 32, IsSignedInteger: true })
        {
            if (TryCastNumericImplicit(ctx, new TypedValue(value.Value, BifyType.CreateI32(ctx)), targetType,
                    out var res))
            {
                return res;
            }
        }

        if (value.Type is RefType fromRef && targetType is RefType toRef && fromRef.Name == toRef.Name)
        {
            if (fromRef.InnerType is EnumType fromRefEnum && toRef.InnerType is EnumType toRefEnum &&
                fromRefEnum.FullName != toRefEnum.FullName)
            {
                return ctx.Fail<TypedValue>($"cannot convert '{fromRef.Name}' to '{toRef.Name}'",
                    DiagnosticKind.TYPE);
            }

            if (fromRef.IsConst && !toRef.IsConst)
            {
                return ctx.Fail<TypedValue>($"cannot convert const reference to mutable reference.",
                    DiagnosticKind.TYPE);
            }

            return value;
        }

        if (value.Type is RefType refType && targetType is PointerType targetPtr && targetPtr is not RawPointerType)
        {
            if (refType.InnerType is StructType fromStructInner
                && targetPtr.InnerType is StructType toStructInner
                && fromStructInner.FullName == toStructInner.FullName)
            {
                if (!ctx.CurrentScope.IsUnsafe)
                    return ctx.Fail<TypedValue>(
                        $"implicit conversion from '{refType.Name}' to '{targetPtr.Name}' requires unsafe context",
                        DiagnosticKind.TYPE);

                return new TypedValue(value.Value, targetPtr, value.IsWeak);
            }

            return ctx.Fail<TypedValue>($"cannot convert '{refType.Name}' to '{targetPtr.Name}'",
                DiagnosticKind.TYPE);
        }

        if (value.Type is StructType valStruct && targetType is StructType targetStruct)
        {
            if (valStruct.FullName == targetStruct.FullName)
                return value;

            return ctx.Fail<TypedValue>($"cannot convert '{valStruct.FullName}' to '{targetStruct.FullName}'",
                DiagnosticKind.TYPE);
        }

        if (value.Type is PointerType ptr && targetType is PointerType tgtPtr)
        {
            if (ptr is RawPointerType && tgtPtr is RawPointerType)
                return value;
            if (ptr.InnerType is ICompositeType composite && tgtPtr.InnerType is ICompositeType targetComposite)
            {
                if (composite.FullName == targetComposite.FullName)
                    return value;
                else

                    return ctx.Fail<TypedValue>($"cannot convert '{ptr.Name}' to '{tgtPtr.Name}'", DiagnosticKind.TYPE);
            }

            if (ptr.InnerType is EnumType ptrEnum && tgtPtr.InnerType is EnumType tgtPtrEnum)
            {
                if (ptrEnum.FullName == tgtPtrEnum.FullName)
                    return value;

                return ctx.Fail<TypedValue>($"cannot convert '{ptr.Name}' to '{tgtPtr.Name}'", DiagnosticKind.TYPE);
            }

            if (ptr.InnerType is EnumType || tgtPtr.InnerType is EnumType)
            {
                return ctx.Fail<TypedValue>($"cannot convert '{ptr.Name}' to '{tgtPtr.Name}'", DiagnosticKind.TYPE);
            }
            else if (tgtPtr is RawPointerType)
            {
                return ctx.Fail<TypedValue>($"cannot convert '{ptr.Name}' to '{tgtPtr.Name}'", DiagnosticKind.TYPE);
            }
            else if (ptr.InnerType.Name == tgtPtr.InnerType.Name)
            {
                return value;
            }
            else
            {
                return ctx.Fail<TypedValue>($"cannot convert '{ptr.Name}' to '{tgtPtr.Name}'", DiagnosticKind.TYPE);
            }
        }

        if (value.Type.Name == targetType.Name)
            return value;

        if (TryCastNumericImplicit(ctx, value, targetType, out var numeric))
            return numeric;

        if (value.Type.Name == "null" && targetType.Type.Kind == LLVMTypeKind.LLVMPointerTypeKind)
            return new TypedValue(LLVMValueRef.CreateConstPointerNull(targetType.Type), targetType);
        return ctx.Fail<TypedValue>($"cannot convert '{value.Type.Name}' to '{targetType.Name}'",
            DiagnosticKind.TYPE);
    }


    public static TypedValue ExplicitCast(CodeGenContext ctx, TypedValue value, BifyType targetType)
    {
        if (value.Type is StructType valStruct && targetType is StructType targetStruct)
        {
            if (valStruct.FullName == targetStruct.FullName)
                return value;

            return ctx.Fail<TypedValue>($"cannot cast '{valStruct.FullName}' to '{targetStruct.FullName}'",
                DiagnosticKind.CAST);
        }

        if (value.Type is EnumType valEnum && targetType is EnumType targetEnum)
            return valEnum.FullName == targetEnum.FullName ? value : new TypedValue(value.Value, targetEnum);

        if (value.Type is EnumType && targetType.IsInteger &&
            TryCastNumericExplicit(ctx, new TypedValue(value.Value, BifyType.CreateI32(ctx)), targetType,
                out var enumToInt))
            return enumToInt;

        if (value.Type.IsInteger && targetType is EnumType intToEnum &&
            TryCastNumericExplicit(ctx, value, BifyType.CreateI32(ctx), out var rawI32))
            return new TypedValue(rawI32.Value, intToEnum);

        if ((value.Type is EnumType || targetType is EnumType) && !CanImplicitCast(value.Type, targetType))
            return ctx.Fail<TypedValue>($"cannot cast '{value.Type.Name}' to '{targetType.Name}'", DiagnosticKind.CAST);

        if (value.Type.Name == targetType.Name)
            return value;

        if (value.Type is RefType refType && targetType is PointerType)
        {
            if (refType.InnerType is not StructType)
                return ctx.Fail<TypedValue>($"cannot cast '{value.Type.Name}' to '{targetType.Name}'",
                    DiagnosticKind.CAST);

            return CastPointer(ctx, value, targetType, "cast_ptr");
        }

        if (value.Type is PointerType &&
            targetType is PointerType)
            return value.Type.Name == "null" ? value : CastPointer(ctx, value, targetType, "cast_ptr");

        if (CanImplicitCast(value.Type, targetType))
            return ImplicitCast(ctx, value, targetType);

        if (TryCastNumericExplicit(ctx, value, targetType, out var numeric))
            return numeric;

        if (value.Type is PointerType && targetType.IsInteger)
            return new TypedValue(ctx.Builder.BuildPtrToInt(value.Value, targetType.Type, "cast_ptrtoi"), targetType);

        if (value.Type.IsInteger && targetType is PointerType)
            return new TypedValue(ctx.Builder.BuildIntToPtr(value.Value, targetType.Type, "cast_itoptr"), targetType);

        return ctx.Fail<TypedValue>($"cannot cast '{value.Type.Name}' to '{targetType.Name}'", DiagnosticKind.CAST);
    }


    private static TypedValue CastPointer(CodeGenContext ctx, TypedValue value, BifyType targetType, string irName)
    {
        if (!ctx.CurrentScope.IsUnsafe)
        {
            return ctx.Fail<TypedValue>("pointer casts require unsafe context.", DiagnosticKind.CAST);
        }

        var result = new TypedValue(value.Value, targetType, value.IsWeak);
        return result;
    }

    private static bool TryCastNumericImplicit(
        CodeGenContext ctx,
        TypedValue value,
        BifyType targetType,
        out TypedValue result)
    {
        if (value.Type.IsInteger && targetType.IsInteger && CanImplicitCastInteger(value.Type, targetType))
        {
            if (value.Type.IntegerBitWidth == targetType.IntegerBitWidth)
            {
                result = new TypedValue(value.Value, targetType);
                return true;
            }

            var extended = value.Type.IsSignedInteger
                ? ctx.Builder.BuildSExt(value.Value, targetType.Type, "conv_sext")
                : ctx.Builder.BuildZExt(value.Value, targetType.Type, "conv_zext");
            result = new TypedValue(extended, targetType);
            return true;
        }

        if (value.Type.IsInteger && targetType.Name is "float" or "double")
        {
            var tag = targetType.Name == "float" ? "conv_itof" : "conv_itod";
            var fp = value.Type.IsSignedInteger
                ? ctx.Builder.BuildSIToFP(value.Value, targetType.Type, tag)
                : ctx.Builder.BuildUIToFP(value.Value, targetType.Type, tag);
            result = new TypedValue(fp, targetType);
            return true;
        }

        if (value.Type.Name == "float" && targetType.Name == "double")
        {
            result = new TypedValue(ctx.Builder.BuildFPExt(value.Value, targetType.Type, "conv_ftod"), targetType);
            return true;
        }

        if (value.Type.Name == "bool" && targetType.IsInteger)
        {
            result = new TypedValue(ctx.Builder.BuildZExt(value.Value, targetType.Type, "conv_btoi"), targetType);
            return true;
        }

        if (value.Type.IsInteger && targetType.Name == "bool")
        {
            var zero = LLVMValueRef.CreateConstInt(value.Value.TypeOf, 0, false);
            result = new TypedValue(ctx.Builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, value.Value, zero, "conv_itob"),
                targetType);
            return true;
        }

        result = default;
        return false;
    }

    private static bool TryCastNumericExplicit(
        CodeGenContext ctx,
        TypedValue value,
        BifyType targetType,
        out TypedValue result)
    {
        if (value.Type.IsInteger && targetType.IsInteger)
        {
            if (value.Type.IntegerBitWidth == targetType.IntegerBitWidth)
            {
                result = new TypedValue(value.Value, targetType);
                return true;
            }

            if (value.Type.IntegerBitWidth > targetType.IntegerBitWidth)
            {
                result = new TypedValue(ctx.Builder.BuildTrunc(value.Value, targetType.Type, "cast_trunc"), targetType);
                return true;
            }

            var extended = value.Type.IsSignedInteger
                ? ctx.Builder.BuildSExt(value.Value, targetType.Type, "cast_sext")
                : ctx.Builder.BuildZExt(value.Value, targetType.Type, "cast_zext");
            result = new TypedValue(extended, targetType);
            return true;
        }

        if (value.Type.Name is "float" or "double" && targetType.IsInteger)
        {
            var intVal = targetType.IsSignedInteger
                ? ctx.Builder.BuildFPToSI(value.Value, targetType.Type, "cast_fptosi")
                : ctx.Builder.BuildFPToUI(value.Value, targetType.Type, "cast_fptoui");
            result = new TypedValue(intVal, targetType);
            return true;
        }

        if (value.Type.Name == "double" && targetType.Name == "float")
        {
            result = new TypedValue(ctx.Builder.BuildFPTrunc(value.Value, targetType.Type, "cast_fptrunc"), targetType);
            return true;
        }

        if (value.Type.Name is "float" or "double" && targetType.Name == "bool")
        {
            var zero = LLVMValueRef.CreateConstReal(value.Value.TypeOf, 0.0);
            result = new TypedValue(
                ctx.Builder.BuildFCmp(LLVMRealPredicate.LLVMRealONE, value.Value, zero, "cast_fptobool"), targetType);
            return true;
        }

        if (value.Type.Name == "bool" && targetType.Name is "float" or "double")
        {
            result = new TypedValue(ctx.Builder.BuildUIToFP(value.Value, targetType.Type, "cast_uitofp"), targetType);
            return true;
        }

        result = default;
        return false;
    }

    private static LLVMValueRef MapTagSwitch(CodeGenContext ctx, LLVMValueRef val, Dictionary<int, int> map)
    {
        var entries = map.Where(kv => kv.Key != kv.Value).ToList();
        if (entries.Count == 0)
        {
            return val;
        }
        var intType = ctx.Context.Int32Type;
        var fn = ctx.Builder.InsertBlock.Parent;
        var defaultBb = ctx.Context.AppendBasicBlock(fn, "tag.default");
        var mergeBb = ctx.Context.AppendBasicBlock(fn, "tag.merge");

        var sw = ctx.Builder.BuildSwitch(val, defaultBb, (uint)entries.Count);

        var incomingVals = new LLVMValueRef[entries.Count + 1];
        var incomingBlocks = new LLVMBasicBlockRef[entries.Count + 1];

        for (int i = 0; i < entries.Count; i++)
        {
            var (from, to) = entries[i];
            var caseBb = ctx.Context.AppendBasicBlock(fn, $"tag.{from}");
            sw.AddCase(LLVMValueRef.CreateConstInt(intType, (ulong)from), caseBb);

            ctx.Builder.PositionAtEnd(caseBb);
            ctx.Builder.BuildBr(mergeBb);

            incomingVals[i] = LLVMValueRef.CreateConstInt(intType, (ulong)to);
            incomingBlocks[i] = caseBb;
        }

        ctx.Builder.PositionAtEnd(defaultBb);
        ctx.Builder.BuildBr(mergeBb);
        incomingVals[^1] = val;
        incomingBlocks[^1] = defaultBb;

        ctx.Builder.PositionAtEnd(mergeBb);
        var phi = ctx.Builder.BuildPhi(intType, "tag.mapped");
        phi.AddIncoming(incomingVals, incomingBlocks, (uint)incomingVals.Length);
        return phi;
    }
}
