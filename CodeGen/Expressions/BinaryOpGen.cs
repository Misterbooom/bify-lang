#nullable enable
using System;
using System.Data;
using System.Reflection.Metadata;
using BifyLang.Ast;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.CodeGen.Core.Types.Service;
using BifyLang.Exceptions;
using BifyLang.Lexer;
using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Expressions;

public class BinaryOpGen
{
    public static TypedValue EmitBinaryOp(CodeGenContext ctx, ExpressionDispatcher dispatcher, AstBinaryOp binaryOp)
    {
        var op = binaryOp.Token.Type;
        if (op is TokenType.AND or TokenType.OR)
            return EmitLogical(ctx, dispatcher, binaryOp, op);

        using (ctx.HeapControl.BeginTempScope())
        {
            TypedValue left = dispatcher.EmitExpression(binaryOp.Left);
            TypedValue right = dispatcher.EmitExpression(binaryOp.Right);
            return EmitBinary(ctx, op, left, right, binaryOp);
        }

    }

    private static TypedValue EmitLogical(CodeGenContext ctx, ExpressionDispatcher dispatcher, AstBinaryOp binaryOp, TokenType op)
    {
        TypedValue left;
        using (ctx.HeapControl.BeginTempScope())
            left = dispatcher.EmitExpression(binaryOp.Left);
        if (left.Type.Name != "bool")
            return ctx.Fail<TypedValue>($"Operator '{op}' is not supported for '{left.Type.Name}'", DiagnosticKind.TYPE, binaryOp);

        var isAnd = op == TokenType.AND;
        var function = ctx.FunctionEntry.Parent;
        var rhsBlock = function.AppendBasicBlock(isAnd ? "and_rhs" : "or_rhs");
        var mergeBlock = function.AppendBasicBlock(isAnd ? "and_merge" : "or_merge");

        var entryBlock = ctx.Builder.InsertBlock;
        if (isAnd)
            ctx.Builder.BuildCondBr(left.Value, rhsBlock, mergeBlock);
        else
            ctx.Builder.BuildCondBr(left.Value, mergeBlock, rhsBlock);

        ctx.Builder.PositionAtEnd(rhsBlock);
        TypedValue right;
        using (ctx.HeapControl.BeginTempScope())
            right = dispatcher.EmitExpression(binaryOp.Right);
        if (right.Type.Name != "bool")
            return ctx.Fail<TypedValue>($"Operator '{op}' is not supported between 'bool' and '{right.Type.Name}'", DiagnosticKind.TYPE, binaryOp);

        var rightExitBlock = ctx.Builder.InsertBlock;
        if (rightExitBlock.Terminator.Handle == IntPtr.Zero)
            ctx.Builder.BuildBr(mergeBlock);

        ctx.Builder.PositionAtEnd(mergeBlock);
        var boolType = BifyType.CreateBool(ctx);
        var phi = ctx.Builder.BuildPhi(boolType.Type, "logical_tmp");
        var shortCircuitVal = LLVMValueRef.CreateConstInt(boolType.Type, isAnd ? 0UL : 1UL);

        phi.AddIncoming(new[] { shortCircuitVal, right.Value }, new[] { entryBlock, rightExitBlock }, 2);
        return new TypedValue(phi, boolType);
    }

    public static TypedValue EmitBinary(CodeGenContext ctx, TokenType op, TypedValue left, TypedValue right, AstNode? node = null)
    {
        if (left.Type is EnumType leftEnum && right.Type is EnumType rightEnum)
        {
            bool compatible = leftEnum.FullName == rightEnum.FullName
                || leftEnum.IsSubErrorOf(rightEnum)
                || rightEnum.IsSubErrorOf(leftEnum);
            if (!compatible)
                return ctx.Fail<TypedValue>(
                    $"operator '{op}' is not supported between '{leftEnum.Name}' and '{rightEnum.Name}'",
                    DiagnosticKind.TYPE, node);

            var boolType = BifyType.CreateBool(ctx);
            return op switch
            {
                TokenType.EQ or TokenType.EQEQ => new TypedValue(
                    ctx.Builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, left.Value, right.Value, "enumeq"), boolType),
                TokenType.NEQ => new TypedValue(
                    ctx.Builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, left.Value, right.Value, "enumneq"), boolType),
                _ => ctx.Fail<TypedValue>(
                    $"operator '{op}' is not supported for '{leftEnum.Name}'",
                    DiagnosticKind.TYPE, node)
            };
        }

        if (left.Type.IsInteger && right.Type.IsInteger)
        {
            var commonType = ResolveCommonIntegerType(left.Type, right.Type);
            if (commonType == null)
                return ctx.Fail<TypedValue>($"Operator '{op}' is not supported between '{left.Type.Name}' and '{right.Type.Name}'", DiagnosticKind.TYPE, node);

            var leftVal = TypeCaster.ImplicitCast(ctx, left, commonType).Value;
            var rightVal = TypeCaster.ImplicitCast(ctx, right, commonType).Value;
            return EmitIntBinary(ctx, op, leftVal, rightVal, commonType, node);
        }

        if (left.Type.Name is "float" or "double" || right.Type.Name is "float" or "double")
        {
            var targetType = (left.Type.Name == "double" || right.Type.Name == "double")
                ? BifyType.CreateDouble(ctx)
                : BifyType.CreateFloat(ctx);
            var leftVal = TypeCaster.ImplicitCast(ctx, left, targetType).Value;
            var rightVal = TypeCaster.ImplicitCast(ctx, right, targetType).Value;
            return EmitFloatBinary(ctx, op, leftVal, rightVal, targetType, node);
        }

        if (left.Type.Name == "bool" && right.Type.Name == "bool")
            return EmitBoolBinary(ctx, op, left.Value, right.Value);

        if (left.Type.Name == "string" && right.Type.Name == "string")
            return new StringCompareGen(ctx).Emit(op, left.Value, right.Value);
        if (left.Type is PointerType leftPtr && right.Type.IsInteger)
        {
            return EmitPointerOp(ctx, op, left, right, node);
        }
        if (left.Type.Type.Kind == LLVMTypeKind.LLVMPointerTypeKind &&
            right.Type.Type.Kind == LLVMTypeKind.LLVMPointerTypeKind)
            return EmitPointerComparison(ctx, op, left.Value, right.Value);

        return ctx.Fail<TypedValue>($"Operator '{op}' is not supported between '{left.Type.Name}' and '{right.Type.Name}'", DiagnosticKind.TYPE);
    }

    private static TypedValue EmitPointerOp(CodeGenContext ctx, TokenType op, TypedValue ptr, TypedValue right,
        AstNode? fallbackNode)
    {
        var ptrType = (PointerType)ptr.Type;
        if (ptrType is RawPointerType)
        {
            return ctx.Fail<TypedValue>("cannot perform operations on raw pointer", DiagnosticKind.TYPE, fallbackNode);
        }

        if (!ctx.CurrentScope.IsUnsafe)
        {
            return ctx.Fail<TypedValue>("pointer operations require unsafe context", DiagnosticKind.TYPE, fallbackNode);
        }
        BifyDebug.Log($"pointer: {ptr.Value}");
        var isNull = ctx.RuntimePanic.EmitNullCheck(ptr.Value, fallbackNode);
        BifyDebug.Log($"Isnull: {isNull}");
        switch (op)
        {
            case TokenType.ADD:
                return new TypedValue(ctx.Builder.BuildGEP2(ptrType.InnerType.Type, ptr.Value, [right.Value], "add_offset".AsSpan()), ptrType);
            case TokenType.SUB:
                var neg = ctx.Builder.BuildNeg(right.Value, "neg_pointer_offeset");
                return new TypedValue(ctx.Builder.BuildGEP2(ptrType.InnerType.Type, ptr.Value, [neg], "sub_offfset".AsSpan()), ptrType);
           default:
               return ctx.Fail<TypedValue>($"Unsupported pointer operation: '{op}'", DiagnosticKind.TYPE,
                   fallbackNode);
        }
    }
    private static BifyType? ResolveCommonIntegerType(BifyType left, BifyType right)
    {
        if (left.Name == right.Name)
            return left;
        if (TypeCaster.CanImplicitCast(left, right))
            return right;
        if (TypeCaster.CanImplicitCast(right, left))
            return left;
        return null;
    }

    private static TypedValue EmitIntBinary(CodeGenContext ctx, TokenType op, LLVMValueRef left, LLVMValueRef right, BifyType intType, AstNode? node)
    {
        var boolType = BifyType.CreateBool(ctx);
        bool signed = intType.IsSignedInteger;

        switch (op)
        {
            case TokenType.ADD:
                return new TypedValue(ctx.Builder.BuildAdd(left, right, "addtmp"), intType);
            case TokenType.SUB:
                return new TypedValue(ctx.Builder.BuildSub(left, right, "subtmp"), intType);
            case TokenType.MUL:
                return new TypedValue(ctx.Builder.BuildMul(left, right, "multmp"), intType);
            case TokenType.DIV:
                ctx.RuntimePanic.EmitDivByZeroCheck(right, intType, node);
                return new TypedValue(signed ? ctx.Builder.BuildSDiv(left, right, "divtmp") : ctx.Builder.BuildUDiv(left, right, "divtmp"), intType);
            case TokenType.MOD:
                ctx.RuntimePanic.EmitDivByZeroCheck(right, intType, node);
                return new TypedValue(signed ? ctx.Builder.BuildSRem(left, right, "modtmp") : ctx.Builder.BuildURem(left, right, "modtmp"), intType);

            case TokenType.EQ or TokenType.EQEQ:
                return new TypedValue(ctx.Builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, left, right, "eqtmp"), boolType);
            case TokenType.NEQ:
                return new TypedValue(ctx.Builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, left, right, "neqtmp"), boolType);
            case TokenType.LT:
                return new TypedValue(ctx.Builder.BuildICmp(signed ? LLVMIntPredicate.LLVMIntSLT : LLVMIntPredicate.LLVMIntULT, left, right, "lttmp"), boolType);
            case TokenType.LTE or TokenType.LTEQ:
                return new TypedValue(ctx.Builder.BuildICmp(signed ? LLVMIntPredicate.LLVMIntSLE : LLVMIntPredicate.LLVMIntULE, left, right, "ltetmp"), boolType);
            case TokenType.GT:
                return new TypedValue(ctx.Builder.BuildICmp(signed ? LLVMIntPredicate.LLVMIntSGT : LLVMIntPredicate.LLVMIntUGT, left, right, "gttmp"), boolType);
            case TokenType.GTE or TokenType.GTEQ:
                return new TypedValue(ctx.Builder.BuildICmp(signed ? LLVMIntPredicate.LLVMIntSGE : LLVMIntPredicate.LLVMIntUGE, left, right, "gtetmp"), boolType);

            case TokenType.BIT_AND or TokenType.BITAND:
                return new TypedValue(ctx.Builder.BuildAnd(left, right, "andtmp"), intType);
            case TokenType.BIT_OR or TokenType.BITOR:
                return new TypedValue(ctx.Builder.BuildOr(left, right, "ortmp"), intType);
            case TokenType.BIT_XOR or TokenType.BITXOR:
                return new TypedValue(ctx.Builder.BuildXor(left, right, "xortmp"), intType);

            default:
                return ctx.Fail<TypedValue>($"Unsupported binary operator: {op}", DiagnosticKind.SYNTAX);
        }
    }

    private static TypedValue EmitFloatBinary(CodeGenContext ctx, TokenType op, LLVMValueRef left, LLVMValueRef right,
        BifyType floatType, AstNode? node)
    {
        var boolType = BifyType.CreateBool(ctx);

        switch (op)
        {
            case TokenType.ADD:
                return new TypedValue(ctx.Builder.BuildFAdd(left, right, "faddtmp"), floatType);
            case TokenType.SUB:
                return new TypedValue(ctx.Builder.BuildFSub(left, right, "fsubtmp"), floatType);
            case TokenType.MUL:
                return new TypedValue(ctx.Builder.BuildFMul(left, right, "fmultmp"), floatType);
            case TokenType.DIV:
                ctx.RuntimePanic.EmitDivByZeroCheck(right, floatType, node);
                return new TypedValue(ctx.Builder.BuildFDiv(left, right, "fdivtmp"), floatType);
            case TokenType.MOD:
                ctx.RuntimePanic.EmitDivByZeroCheck(right, floatType, node);
                return new TypedValue(ctx.Builder.BuildFRem(left, right, "fremtmp"), floatType);

            case TokenType.EQ or TokenType.EQEQ:
                return new TypedValue(ctx.Builder.BuildFCmp(LLVMRealPredicate.LLVMRealOEQ, left, right, "feqtmp"), boolType);
            case TokenType.NEQ:
                return new TypedValue(ctx.Builder.BuildFCmp(LLVMRealPredicate.LLVMRealONE, left, right, "fneqtmp"), boolType);
            case TokenType.LT:
                return new TypedValue(ctx.Builder.BuildFCmp(LLVMRealPredicate.LLVMRealOLT, left, right, "flttmp"), boolType);
            case TokenType.LTE or TokenType.LTEQ:
                return new TypedValue(ctx.Builder.BuildFCmp(LLVMRealPredicate.LLVMRealOLE, left, right, "fltetmp"), boolType);
            case TokenType.GT:
                return new TypedValue(ctx.Builder.BuildFCmp(LLVMRealPredicate.LLVMRealOGT, left, right, "fgttmp"), boolType);
            case TokenType.GTE or TokenType.GTEQ:
                return new TypedValue(ctx.Builder.BuildFCmp(LLVMRealPredicate.LLVMRealOGE, left, right, "fgtetmp"), boolType);

            default:
                return ctx.Fail<TypedValue>($"Unsupported float binary operator: {op}", DiagnosticKind.SYNTAX);
        }
    }

    private static TypedValue EmitBoolBinary(CodeGenContext ctx, TokenType op, LLVMValueRef left, LLVMValueRef right)
    {
        var boolType = BifyType.CreateBool(ctx);

        return op switch
        {
            TokenType.AND => new TypedValue(ctx.Builder.BuildAnd(left, right, "andtmp"), boolType),
            TokenType.OR => new TypedValue(ctx.Builder.BuildOr(left, right, "ortmp"), boolType),
            TokenType.EQ or TokenType.EQEQ => new TypedValue(
                ctx.Builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, left, right, "eqtmp"), boolType),
            TokenType.NEQ => new TypedValue(ctx.Builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, left, right, "neqtmp"),
                boolType),

            _ => ctx.Fail<TypedValue>($"Unsupported boolean binary operator: {op}", DiagnosticKind.SYNTAX)
        };
    }

    private static TypedValue EmitPointerComparison(CodeGenContext ctx, TokenType op, LLVMValueRef left,
        LLVMValueRef right)
    {
        var boolType = BifyType.CreateBool(ctx);

        return op switch
        {
            TokenType.EQ or TokenType.EQEQ => new TypedValue(
                ctx.Builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, left, right, "ptreq"), boolType),
            TokenType.NEQ => new TypedValue(ctx.Builder.BuildICmp(LLVMIntPredicate.LLVMIntNE, left, right, "ptrneq"),
                boolType),
            _ => ctx.Fail<TypedValue>($"Unsupported pointer comparison operator: {op}", DiagnosticKind.SYNTAX)
        };
    }
}
