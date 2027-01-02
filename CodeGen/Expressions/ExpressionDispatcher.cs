using System;
using BifyLang.Ast;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.CodeGen.Core.Types.Service;
using BifyLang.Exceptions;
using BifyLang.Lexer;

namespace BifyLang.CodeGen.Expressions;

public class ExpressionDispatcher(CodeGenContext ctx) : CodeGenBase(ctx)
{

    public TypedValue EmitExpression(AstNode node, BifyType? expectedType = null)
    {
        if (node == null)
        {
           throw new ArgumentNullException(nameof(node));
        }
        if (node is AstPoison || node.IsPoison)
        {
            return AbortPoison<TypedValue>();
        }

        TypedValue value = node switch
        {
            AstInteger integer => LiteralGen.EmitInteger(_ctx, integer, expectedType),
            AstFloat floatNode => LiteralGen.EmitFloat(_ctx, floatNode),
            AstBoolean boolean => LiteralGen.EmitBool(_ctx, boolean),
            AstString str => LiteralGen.EmitString(_ctx, (string)str.Value, str.Token.Type == TokenType.CHAR),
            AstNull nullNode => LiteralGen.EmitNull(_ctx, nullNode),
            AstIdentifier identifier => IdentifierGen.EmitIdentifier(_ctx, identifier),
            AstBinaryOp binaryOp => BinaryOpGen.EmitBinaryOp(_ctx, this, binaryOp),
            AstCast cast => CastGen.EmitCast(_ctx, this, cast),
            AstUnaryOperator unaryOperator => new UnaryOpGen(_ctx).EmitUnaryOperator(unaryOperator),
            AstCall astCall => new CallGen(_ctx).EmitCall(astCall),
            AstIs astIs => CastGen.EmitIs(_ctx, this, astIs),
            AstArray astArray => new ArrayGen(_ctx).EmitArray(astArray, expectedType),
            AstNew astNew => new NewGen(_ctx).EmitNew(astNew),
            AstMemberAccess astMemberAccess => new MemberAccessGen(_ctx).EmitMemberAccess(astMemberAccess),
            AstTry astTry => new TryGen(_ctx).EmitTry(astTry),
            AstIndexOperator astIndexOperator => new IndexOpGen(_ctx).EmitIndexOp(astIndexOperator),
            AstCatch astCatch => new CatchGen(_ctx).EmitCatch(astCatch),
            _ => Fail<TypedValue>($"'{node.Token.Value}' is not an expression", DiagnosticKind.SYNTAX, node),
        };
        if ((value.IsReference || value.Type is UnionType { HasArc: true }) && node is AstCall or AstNew or AstArray)
        {
            _ctx.HeapControl.TrackTemp(value);
        }
        return value;
    }
}
