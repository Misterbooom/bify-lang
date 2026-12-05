#nullable enable
using BifyLang.Ast;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Emitters;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.CodeGen.Core.Types.Service;
using BifyLang.Exceptions;
using BifyLang.Lexer;
using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Expressions;

public class UnaryOpGen(CodeGenContext ctx) : CodeGenBase(ctx)
{

    public TypedValue EmitUnaryOperator(AstUnaryOperator op, bool isStatement = false)
    {
        if (op.Token.Type is TokenType.INCREMENT or TokenType.DECREMENT)
        {
            return HandleIncDec(op);
        }

        if (op.Token.Type is TokenType.REF)
        {
            return HandleRef(op);
        }
        if (isStatement)
        {
            return Fail<TypedValue>("invalid statement", DiagnosticKind.SYNTAX, op);
        }

        var value = new ExpressionDispatcher(_ctx).EmitExpression(op.Operand);
        return op.Token.Type switch
        {
            TokenType.SUB => HandleNeg(value, op),
            TokenType.ADD => HandlePos(value, op),
            TokenType.NOT => HandleNot(value, op),
            _ => Fail<TypedValue>($"Unexpected unary operator: {op.Token.Value}", DiagnosticKind.SYNTAX, op)

        };
    }

    private (LLVMValueRef Pointer, BifyType Type) ResolveTarget(AstUnaryOperator op)
    {
        LValue lvalue = new LValueResolver(_ctx).ResolveLValue(op.Operand);

        if (lvalue.IsConstant)
            return Fail<(LLVMValueRef, BifyType)>($"Cannot mutate constant field", DiagnosticKind.TYPE, op);

        return (lvalue.Pointer, lvalue.Type );
    }

    private TypedValue HandleIncDec(AstUnaryOperator op)
    {
        var (pointer, type) = ResolveTarget(op);
        var curr = _ctx.Builder.BuildLoad2(type.Type, pointer, "lvalue_load");
        var isInc = op.Token.Type == TokenType.INCREMENT;

        LLVMValueRef next;
        if (type.IsInteger)
        {
            var step = LLVMValueRef.CreateConstInt(type.Type, 1, type.IsSignedInteger);
            next = isInc ? _ctx.Builder.BuildAdd(curr, step, "inc") : _ctx.Builder.BuildSub(curr, step, "dec");
        }
        else if (type.Name is "float" or "double")
        {
            var step = LLVMValueRef.CreateConstReal(type.Type, 1.0);
            next = isInc ? _ctx.Builder.BuildFAdd(curr, step, "finc") : _ctx.Builder.BuildFSub(curr, step, "fdec");
        }
        else
        {
            return Fail<TypedValue>($"Operator '{op.Token.Value}' is not supported for type '{type.Name}'", DiagnosticKind.TYPE, op);
        }

        _ctx.Builder.BuildStore(next, pointer);
        return new TypedValue(op.IsPrefix ? next : curr, type);
    }

    private TypedValue HandleRef(AstUnaryOperator op)
    {
        LValue lValue =  new LValueResolver(_ctx).ResolveLValue(op.Operand);
        return new TypedValue(lValue.Pointer,new RefType( $"ref {lValue.Type.Name}", lValue.Type, lValue.Type.Type, lValue.IsConstant));
    }
    private TypedValue HandleNeg(TypedValue val, AstUnaryOperator op)
    {
        if (val.Type.IsSignedInteger)
            return new TypedValue(_ctx.Builder.BuildNeg(val.Value, "negtmp"), val.Type);

        if (val.Type.Name is "float" or "double")
            return new TypedValue(_ctx.Builder.BuildFNeg(val.Value, "fnegtmp"), val.Type);

        return Fail<TypedValue>($"Cannot negate type '{val.Type.Name}'", DiagnosticKind.TYPE, op);
    }

    private TypedValue HandlePos(TypedValue val, AstUnaryOperator op)
    {
        if (val.Type.IsInteger || val.Type.Name is "float" or "double")
            return val;

        return Fail<TypedValue>($"Cannot apply '+' to type '{val.Type.Name}'", DiagnosticKind.TYPE, op);
    }

    private TypedValue HandleNot(TypedValue val, AstUnaryOperator op)
    {
        var boolType = BifyType.CreateBool(_ctx);
        if (val.Type.Name == "bool")
            return new TypedValue(_ctx.Builder.BuildNot(val.Value, "nottmp"), boolType);

        if (val.Type.IsInteger)
        {
            var zero = LLVMValueRef.CreateConstInt(val.Type.Type, 0, false);
            return new TypedValue(_ctx.Builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, val.Value, zero, "nottmp"), boolType);
        }

        return Fail<TypedValue>($"Cannot apply '!' to type '{val.Type.Name}'", DiagnosticKind.TYPE, op);
    }
}
