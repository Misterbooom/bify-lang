using System;
using BifyLang.Ast;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Emitters;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.CodeGen.Core.Types.Service;
using BifyLang.Exceptions;

namespace BifyLang.CodeGen.Expressions;

public class IndexOpGen(CodeGenContext ctx) : CodeGenBase(ctx)
{
    public TypedValue EmitIndexOp(AstIndexOperator indexOp)
    {
        LValueResolver resolver = new LValueResolver(_ctx);

        var target = new ExpressionDispatcher(_ctx).EmitExpression(indexOp.TargetNode);
        var index = new ExpressionDispatcher(_ctx).EmitExpression(indexOp.IndexNode);
        if (target.Type is ArrayType arrayType)
        {
            var element = resolver.ResolveArrayElement(arrayType, target.Value, index.Value, indexOp.IndexNode);
            var load = _ctx.Builder.BuildLoad2(arrayType.ItemType.Type, element, "load_arr_elem");
            BifyDebug.Log($"ITEM TYPE : {arrayType.ItemType}");
            return new TypedValue(load, arrayType.ItemType);
        }

        if (target.Type is PointerType pointerType && pointerType is not RawPointerType)
        {
            if (!_ctx.CurrentScope.IsUnsafe)
            {
                _ctx.Fail("pointer operations require unsafe context", DiagnosticKind.TYPE, indexOp.TargetNode);
            }

            _ctx.RuntimePanic.EmitNullCheck(target.Value, indexOp.TargetNode);
            var cast = TypeCaster.ImplicitCast(_ctx, index, BifyType.CreateI64(ctx));
            var gep = _ctx.Builder.BuildGEP2(pointerType.InnerType.Type, target.Value, [cast.Value], "pointer_offset".AsSpan());
            return new TypedValue(_ctx.Builder.BuildLoad2(pointerType.InnerType.Type, gep, "pointer_index"), pointerType.InnerType);

        }
        else
        {
           return Fail<TypedValue>($"cannot use index operator on type '{target.Type.Name}'", DiagnosticKind.TYPE, indexOp.TargetNode);

        }
    }
}
