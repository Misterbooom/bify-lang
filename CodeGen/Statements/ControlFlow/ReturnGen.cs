#nullable enable
using BifyLang.Ast;
using BifyLang.CodeGen.Core;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.CodeGen.Core.Types.Service;
using BifyLang.CodeGen.Expressions;
using BifyLang.Exceptions;
using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Statements.ControlFlow;

public class ReturnGen(CodeGenContext ctx) : CodeGenBase(ctx)
{
    public void EmitReturn(AstReturn astReturn)
    {
        TypedValue? returnValue = null;

        if (astReturn.ArgumentsNode != null)
        {
            var expr = new ExpressionDispatcher(_ctx);
            using (_ctx.HeapControl.BeginTempScope())
            {
                returnValue = TypeCaster.ImplicitCast(_ctx,
                    expr.EmitExpression(astReturn.ArgumentsNode, ctx.FunctionReturnType),
                    _ctx.FunctionReturnType);
                if (_ctx.FunctionReturnType is UnionType unionType)
                {
                    if (returnValue.Value.Type is UnionType retType && retType.Name == unionType.Name)
                    {
                        bool wasTemp = _ctx.HeapControl.ConsumeTemp(returnValue.Value.Value);
                        if (unionType.HasArc && !wasTemp)
                        {
                            var alloc = _ctx.BuildEntryAlloca(unionType.Type, "retUnion");
                            _ctx.Builder.BuildStore(returnValue.Value.Value, alloc);
                            unionType.Retain(_ctx, alloc);
                        }
                    }
                    else
                    {
                        var alloc = _ctx.BuildEntryAlloca(unionType.Type, "retUnion");
                        unionType.Init(_ctx, alloc, returnValue.Value, astReturn.ArgumentsNode);
                        returnValue = new TypedValue(_ctx.Builder.BuildLoad2(unionType.Type, alloc, "loadUnion"),
                            unionType);
                    }
                }
                else if (returnValue.Value.IsReference)
                {
                    bool wasTemp = _ctx.HeapControl.ConsumeTemp(returnValue.Value.Value);
                    if (returnValue.Value.IsWeak)
                    {
                        returnValue = new TypedValue(_ctx.HeapControl.BuildUpgradeWeak(returnValue.Value.Value),
                            returnValue.Value.Type);
                    }
                    else
                    {
                        if (!wasTemp)
                        {
                            _ctx.HeapControl.BuildRetainStrong(returnValue.Value.Value);
                        }
                    }
                }
            }
        }
        else if (_ctx.FunctionReturnType is UnionType unionType)
        {
            var alloca = _ctx.BuildEntryAlloca(unionType.Type, "retUnion");
            unionType.Init(_ctx, alloca,
                new TypedValue(LLVMValueRef.CreateConstInt(_ctx.Context.Int1Type, 0), BifyType.CreateVoid(_ctx)),
                astReturn.ArgumentsNode);
            returnValue = new TypedValue(_ctx.Builder.BuildLoad2(unionType.Type, alloca, "retUnion_load"), unionType);
        }

        _ctx.ReleaseScopesUpTo(null);
        if (_ctx.CurrentScope.IsDestructor)
        {
            var cleanup = _ctx.FunctionEntry.Parent.GetBasicBlock("dtorCleanup");
            _ctx.Builder.BuildBr(cleanup);

            return;
        }

        if (!returnValue.HasValue)
        {
            _ctx.Builder.BuildRetVoid();
        }
        else
        {
            BifyDebug.Log($"Return Type of {_ctx.CurrentScope.FunctionName}: {_ctx.FunctionReturnType}");
            _ctx.Builder.BuildRet(returnValue.Value.Value);
        }
    }
}
