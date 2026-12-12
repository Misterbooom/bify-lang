#nullable enable
using System;
using BifyLang.Ast;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Emitters;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.CodeGen.Core.Types.Service;
using BifyLang.Exceptions;
using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Expressions;

public class CastGen
{
    public static TypedValue EmitCast(CodeGenContext ctx, ExpressionDispatcher dispatcher, AstCast castNode)
    {
        BifyType targetType = TypeResolver.Resolve(castNode.TypeNode, ctx);
        if (new LValueResolver(ctx).TryResolveLValue(castNode.ValueNode, out var lvalue))
        {
            if (lvalue.Type is StructType st && targetType is PointerType ptr &&
                ptr.InnerType is StructType target && st.FullName == target.FullName)
            {
                return new TypedValue(lvalue.Pointer, BifyType.CreatePointer(st, ctx));
            }
        }
        TypedValue value = dispatcher.EmitExpression(castNode.ValueNode);

        if (targetType is ClassType targetNullClass && value.Type.Name == "null")
        {
            if (targetNullClass.Flags.HasFlag(TypeFlags.STATIC))
                return ctx.Fail<TypedValue>($"cannot cast 'null' to static class '{targetNullClass.Name}'", DiagnosticKind.CAST, castNode);

            return new TypedValue(LLVMValueRef.CreateConstPointerNull(targetNullClass.Type), targetNullClass);
        }

        if (targetType is ClassType targetClass && value.Type is ClassType valueClass)
        {
            if (targetClass.Flags.HasFlag(TypeFlags.STATIC) || valueClass.Flags.HasFlag(TypeFlags.STATIC))
                return ctx.Fail<TypedValue>($"cannot cast '{valueClass.Name}' to '{targetClass.Name}'", DiagnosticKind.CAST, castNode);

            if (value.IsWeak)
            {
                var strong = ctx.HeapControl.BuildUpgradeWeak(value.Value);
                value = new TypedValue(strong, value.Type, false);
                ctx.HeapControl.TrackTemp(value);
            }

            var (failBlock, matchBlock) = EmitClassTypeCheck(ctx, value, valueClass, targetClass);

            var nullValue = LLVMValueRef.CreateConstPointerNull(value.Value.TypeOf);
            var res = ctx.Builder.BuildPhi(value.Value.TypeOf, "as_res");
            res.AddIncoming([nullValue, value.Value], [failBlock, matchBlock], 2);

            return new TypedValue(res, targetClass);
        }

        return TypeCaster.ExplicitCast(ctx, value, targetType);
    }

    public static TypedValue EmitIs(CodeGenContext ctx, ExpressionDispatcher dispatcher, AstIs isNode)
    {
        BifyType targetType = TypeResolver.Resolve(isNode.TypeNode, ctx);
        TypedValue value = dispatcher.EmitExpression(isNode.ValueNode);
        if (targetType is not ClassType classType || classType.Flags.HasFlag(TypeFlags.STATIC))
        {
            return ctx.Fail<TypedValue>("'is' requires non-static class as target type", DiagnosticKind.TYPE, isNode);
        }

        if (value.Type is not ClassType valueType || valueType.Flags.HasFlag(TypeFlags.STATIC))
        {
            return ctx.Fail<TypedValue>("'is' requires non-static class as value", DiagnosticKind.TYPE, isNode);
        }

        if (value.IsWeak)
        {
            var strong = ctx.HeapControl.BuildUpgradeWeak(value.Value);
            value = new TypedValue(strong, value.Type, false);
            ctx.HeapControl.TrackTemp(value);
        }

        var (failBlock, matchBlock) = EmitClassTypeCheck(ctx, value, valueType, classType);

        var falseValue = LLVMValueRef.CreateConstInt(ctx.Context.Int1Type, 0, false);
        var trueValue = LLVMValueRef.CreateConstInt(ctx.Context.Int1Type, 1, false);
        var res = ctx.Builder.BuildPhi(ctx.Context.Int1Type, "is_res");
        res.AddIncoming([falseValue, trueValue], [failBlock, matchBlock], 2);

        return new TypedValue(res, BifyType.CreateBool(ctx));
    }

    private static (LLVMBasicBlockRef FailBlock, LLVMBasicBlockRef MatchBlock) EmitClassTypeCheck(
        CodeGenContext ctx,
        TypedValue value,
        ClassType valueType,
        ClassType targetType)
    {
        var function = ctx.FunctionEntry.Parent;
        var failBlock = function.AppendBasicBlock("isNull");
        var checkBlock = function.AppendBasicBlock("notNull");
        var mergeBlock = function.AppendBasicBlock("merge");

        LLVMValueRef isNull = ctx.Builder.BuildIsNull(value.Value, "isNull");
        ctx.Builder.BuildCondBr(isNull, failBlock, checkBlock);

        ctx.Builder.PositionAtEnd(failBlock);
        ctx.Builder.BuildBr(mergeBlock);

        ctx.Builder.PositionAtEnd(checkBlock);
        var minTargetType = LLVMValueRef.CreateConstInt(ctx.Context.Int32Type, (ulong)targetType.MinType, false);
        var maxTargetType = LLVMValueRef.CreateConstInt(ctx.Context.Int32Type, (ulong)targetType.MaxType, false);
        var ptrType = LLVMTypeRef.CreatePointer(ctx.Context.VoidType, 0);
        var typeInfoStruct = ctx.Context.GetStructType([ptrType, ctx.Context.Int32Type, ctx.Context.Int32Type], false);

        var vptr = ctx.Builder.BuildStructGEP2(valueType.LlvmStructType, value.Value, 0, "vptr_slot");
        var vtable = ctx.Builder.BuildLoad2(ptrType, vptr, "vtable");

        var index2 = LLVMValueRef.CreateConstInt(ctx.Context.Int32Type, 1);
        var typeInfoPtr = ctx.Builder.BuildGEP2(ptrType, vtable, [index2], "type_info".AsSpan());
        var typeInfoLoad = ctx.Builder.BuildLoad2(typeInfoPtr.TypeOf, typeInfoPtr, "typeinfo_load");
        var minTypeSlot = ctx.Builder.BuildStructGEP2(typeInfoStruct, typeInfoLoad, 1, "min_type_slot");
        var minType = ctx.Builder.BuildLoad2(ctx.Context.Int32Type, minTypeSlot, "min_value");

        var ge = ctx.Builder.BuildICmp(LLVMIntPredicate.LLVMIntSGE, minType, minTargetType, "ge");
        var le = ctx.Builder.BuildICmp(LLVMIntPredicate.LLVMIntSLE, minType, maxTargetType, "le");
        var inRange = ctx.Builder.BuildAnd(ge, le, "in_range");

        ctx.Builder.BuildCondBr(inRange, mergeBlock, failBlock);
        ctx.Builder.PositionAtEnd(mergeBlock);

        return (failBlock, checkBlock);
    }
}
