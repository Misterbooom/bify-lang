#nullable enable
using BifyLang.Ast;
using BifyLang.CodeGen.Core.Class;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Emitters;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.CodeGen.Core.Types.Service;
using BifyLang.CodeGen.Expressions;
using BifyLang.Exceptions;
using BifyLang.Lexer;
using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Statements;

public class AssignmentGen(CodeGenContext ctx) : CodeGenBase(ctx)
{

    public void EmitAssign(AstAssignmentOperator assignmentOp)
    {
        var lValue = new LValueResolver(_ctx).ResolveLValue(assignmentOp.IdentifierNode);

        TokenType? binOp = assignmentOp.Token.Type switch
        {
            TokenType.ASSIGN => null,
            TokenType.ADDE => TokenType.ADD,
            TokenType.SUBE => TokenType.SUB,
            TokenType.MULE => TokenType.MUL,
            TokenType.DIVE or TokenType.FLOORDIVE => TokenType.DIV,
            _ => Fail<TokenType?>($"unsupported assignment op '{assignmentOp.Token.Value}'", DiagnosticKind.SYNTAX, assignmentOp)
        };

        bool canInitConstField =
            binOp == null &&
            _ctx.CurrentScope.IsConstructor &&
            lValue.Field is { IsStatic: false } &&
            lValue.DeclaringType?.FullName == _ctx.CurrentCompositeType?.FullName;

        if (lValue.IsConstant && !canInitConstField)
            Fail("cannot assign to constant", DiagnosticKind.TYPE, assignmentOp);

        TypedValue value = new ExpressionDispatcher(_ctx).EmitExpression(assignmentOp.ValueNode, lValue.Type);


        if (binOp.HasValue)
        {
            var currentVal = new TypedValue(_ctx.Builder.BuildLoad2(lValue.Type.Type, lValue.Pointer, "loaded_pointer"), lValue.Type);
            value = BinaryOpGen.EmitBinary(_ctx, binOp.Value, currentVal, value, assignmentOp);
            StoreAssignedValue(lValue.Pointer, lValue.Type, value, lValue.IsWeak, allowCharFromInt: true, assignmentOp);
            return;
        }

        StoreAssignedValue(lValue.Pointer, lValue.Type, value, lValue.IsWeak, allowCharFromInt: false, assignmentOp, lValue.IsConstant && canInitConstField);
    }

    private void StoreAssignedValue(LLVMValueRef pointer, BifyType type, TypedValue value, bool isWeak, bool allowCharFromInt, AstNode fallbackNode, bool init = false)
    {
        if (type.IsArcAssignableFrom(value.Type))
        {
            TypedValue casted = TypeCaster.ImplicitCast(_ctx, value, type);
            _ctx.HeapControl.BuildArcAssign(pointer, casted, isWeak);
            return;
        }

        TypedValue scalar = allowCharFromInt && type.IsInteger && value.Type.IsInteger
            ? TypeCaster.ExplicitCast(_ctx, value, type)
            : TypeCaster.ImplicitCast(_ctx, value, type);
        if (type is UnionType unionType)
        {
            if (init)
                unionType.Init(_ctx, pointer, scalar, fallbackNode);
            else
                unionType.Store(_ctx, pointer, scalar, fallbackNode);

            return;
        }
        _ctx.Builder.BuildStore(scalar.Value, pointer);
    }



}
