#nullable enable
using System;
using System.Linq;
using BifyLang.Ast;
using BifyLang.CodeGen.Core;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Emitters.FlowControl;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.CodeGen.Core.Types.Service;
using BifyLang.CodeGen.Expressions;
using BifyLang.Exceptions;
using BifyLang.Lexer;
using LLVMSharp.Interop;

namespace BifyLang.CodeGen.Statements.ControlFlow;

public class SwitchGen(CodeGenContext ctx) : CodeGenBase(ctx)
{
    public void EmitSwitch(AstSwitch astSwitch)
    {
        var currentFunction = _ctx.FunctionEntry.Parent;
        var defaultBlock = currentFunction.AppendBasicBlock("switch.default");
        var endBlock = currentFunction.AppendBasicBlock("switch.end");

        using (_ctx.EnterScope())
        {
            var exprVal = EmitSwitchSubject(astSwitch.ExpressionNode);
            if (exprVal.Type is UnionType unionType)
            {
                if (!AreAllCasesCast(astSwitch))
                {
                    Fail("expected pattern matching case for union type", DiagnosticKind.TYPE, astSwitch);
                }

                EmitUnionSwitch(astSwitch, exprVal, defaultBlock, endBlock, unionType);
            }
            else if (exprVal.Type is not EnumType && exprVal.Type.Type.Kind == LLVMTypeKind.LLVMIntegerTypeKind &&
                     AreAllCasesConstantInts(astSwitch))
                EmitIntegerSwitch(astSwitch, exprVal, defaultBlock, endBlock);
            else
                EmitFallbackSwitch(astSwitch, exprVal, defaultBlock, endBlock);

            _ctx.Builder.PositionAtEnd(defaultBlock);
            if (astSwitch.DefaultNode is not null)
                LoopEmitter.EmitLoopBody(_ctx, defaultBlock, endBlock, _ctx.LoopContext.ContinueBlock, endBlock,
                    astSwitch.DefaultNode.BlockNode, reposition: false);
            else
                _ctx.Builder.BranchIfUnterminated(endBlock);

            _ctx.Builder.FinalizeMergeBlock(endBlock, defaultBlock);
        }
    }

    private TypedValue EmitSwitchSubject(AstNode exprNode)
    {
        TypedValue exprVal;
        using (_ctx.HeapControl.BeginTempScope())
        {
            exprVal = new ExpressionDispatcher(_ctx).EmitExpression(exprNode);
            if (exprVal.IsReference && _ctx.HeapControl.ConsumeTemp(exprVal.Value))
            {
                var alloca = _ctx.BuildEntryAlloca(exprVal.Type.Type, "switch_subj");
                _ctx.Builder.BuildStore(exprVal.Value, alloca);
                _ctx.CurrentScope.Define("$switch_subj", alloca, exprVal.Type, isConstant: true);
            }
        }

        return exprVal;
    }

    private void EmitIntegerSwitch(AstSwitch astSwitch, TypedValue exprVal, LLVMBasicBlockRef defaultBlock,
        LLVMBasicBlockRef endBlock)
    {
        var cases = new (LLVMValueRef Value, LLVMBasicBlockRef Block)[astSwitch.Cases.Count];
        for (int i = 0; i < astSwitch.Cases.Count; i++)
        {
            var caseBlock = _ctx.FunctionEntry.Parent.AppendBasicBlock($"case.{i}");
            using (_ctx.HeapControl.BeginTempScope())
            {
                var caseVal =
                    CoerceSwitchConstant(
                        new ExpressionDispatcher(_ctx).EmitExpression(astSwitch.Cases[i].ValueNode).Value,
                        exprVal.Type.Type,
                        astSwitch.Cases[i].ValueNode);
                cases[i] = (caseVal, caseBlock);
            }
        }

        var switchInst = _ctx.Builder.BuildSwitch(exprVal.Value, defaultBlock, (uint)cases.Length);
        for (int i = 0; i < cases.Length; i++)
        {
            switchInst.AddCase(cases[i].Value, cases[i].Block);
            LoopEmitter.EmitLoopBody(_ctx, cases[i].Block, endBlock, _ctx.LoopContext.ContinueBlock, endBlock,
                astSwitch.Cases[i].BlockNode);
        }
    }

    private void EmitUnionSwitch(AstSwitch astSwitch, TypedValue exprVal, LLVMBasicBlockRef defaultBlock,
        LLVMBasicBlockRef endBlock, UnionType unionType)
    {
        if (astSwitch.Cases.Count == 0)
        {
            _ctx.Builder.BuildBr(defaultBlock);
            return;
        }

        var cases =
            new (LLVMValueRef TagVal, LLVMBasicBlockRef Block, BifyType Type, string VarName, int RealTag)[astSwitch.Cases.Count];
        for (int i = 0; i < astSwitch.Cases.Count; i++)
        {
            _ctx.CurrentLine = astSwitch.Cases[i].LineNumber;
            var cast = (AstCast)astSwitch.Cases[i].ValueNode;
            var id = cast.ValueNode as AstIdentifier
                     ?? Fail<AstIdentifier>("expected identifier in union pattern match", DiagnosticKind.SYNTAX,
                         cast.ValueNode);

            var type = TypeResolver.Resolve(cast.TypeNode, _ctx);
            var tag = unionType.TypeToTag(type);
            if (tag == -1)
            {
                Fail($"type '{type.Name}' is not present in union '{unionType.Name}'", DiagnosticKind.TYPE,
                    cast.TypeNode);
            }

            if (type is EnumType { IsError: true })
            {
                tag = -tag;
            }

            var tagVal = LLVMValueRef.CreateConstInt(_ctx.Context.Int32Type, (ulong)tag, false);
            var caseBlock = _ctx.FunctionEntry.Parent.AppendBasicBlock($"case.{i}");
            cases[i] = (tagVal, caseBlock, type, id.Name, tag);
        }

        var val = _ctx.Builder.BuildExtractValue(exprVal.Value, 0, "tag");
        if (cases.Any(i => i.Type is EnumType { IsError: true, ParentErrors.Count: > 0 }))
        {
            EmitFallBackUnion(cases, val, astSwitch, defaultBlock, endBlock, exprVal);
            return;
        }

        var switchInst = _ctx.Builder.BuildSwitch(val, defaultBlock, (uint)cases.Length);


        for (int i = 0; i < cases.Length; i++)
        {
            var (tagVal, caseBlock, type, varName, _) = cases[i];
            switchInst.AddCase(tagVal, caseBlock);

            _ctx.CurrentLine = astSwitch.Cases[i].LineNumber;
            _ctx.Builder.PositionAtEnd(caseBlock);
            using (_ctx.EnterLoop(endBlock, _ctx.LoopContext.ContinueBlock))
            using (_ctx.EnterScope())
            {
                var alloc = _ctx.BuildEntryAlloca(type.Type, varName);
                var rawPayload = _ctx.Builder.BuildExtractValue(exprVal.Value, 1, "rawPayload");
                var payloadBuf = _ctx.BuildEntryAlloca(rawPayload.TypeOf, "payloadBuf");
                _ctx.Builder.BuildStore(rawPayload, payloadBuf);
                var payload = _ctx.Builder.BuildLoad2(type.Type, payloadBuf, "payloadLoad");
                if (type.IsReference)
                    _ctx.HeapControl.BuildRetainStrong(payload);
                _ctx.Builder.BuildStore(payload, alloc);
                _ctx.CurrentScope.Define(varName, alloc, type, true);
                new StatementDispatcher(_ctx).EmitBlock((AstBlock)astSwitch.Cases[i].BlockNode);
            }

            _ctx.Builder.BranchIfUnterminated(endBlock);
        }
    }

    private void EmitFallBackUnion(
        (LLVMValueRef TagVal, LLVMBasicBlockRef Block, BifyType Type, string VarName, int RealTag)[] cases, LLVMValueRef val,
        AstSwitch astSwitch, LLVMBasicBlockRef defaultBlock, LLVMBasicBlockRef endBlock, TypedValue exprVal)
    {
        for (int i = 0; i < cases.Length; i++)
        {
            var type = cases[i].Type;
            var varName = cases[i].VarName;
            var caseBlock = cases[i].Block;
            var nextBlock = i + 1 < astSwitch.Cases.Count
                ? _ctx.FunctionEntry.Parent.AppendBasicBlock($"switch.next.{i}")
                : defaultBlock;

            _ctx.CurrentLine = astSwitch.Cases[i].LineNumber;

            LLVMValueRef cond;
            if (type is EnumType { IsError: true, ParentErrors.Count: > 0 } enumType)
            {
                cond = EmitParentErrorComparision(enumType, val);
            }
            else
            {
                cond = _ctx.Builder.BuildICmp(LLVMIntPredicate.LLVMIntEQ, val, cases[i].TagVal, "tagFallbackUnion");
            }


            using (_ctx.EnterScope())
            {
                var alloc = _ctx.BuildEntryAlloca(type.Type, varName);
                var rawPayload = _ctx.Builder.BuildExtractValue(exprVal.Value, 1, "rawPayload");
                var payloadBuf = _ctx.BuildEntryAlloca(rawPayload.TypeOf, "payloadBuf");
                _ctx.Builder.BuildStore(rawPayload, payloadBuf);
                var payload = _ctx.Builder.BuildLoad2(type.Type, payloadBuf, "payloadLoad");
                if (type.IsReference)
                    _ctx.HeapControl.BuildRetainStrong(payload);
                _ctx.Builder.BuildStore(payload, alloc);

                _ctx.CurrentScope.Define(varName, alloc, type, true);
                _ctx.Builder.BuildCondBr(cond, caseBlock, nextBlock);
                LoopEmitter.EmitLoopBody(_ctx, caseBlock, endBlock, _ctx.LoopContext.ContinueBlock, endBlock,
                    astSwitch.Cases[i].BlockNode);
                _ctx.Builder.PositionAtEnd(nextBlock);
            }
        }
    }

    private LLVMValueRef EmitParentErrorComparision(EnumType type, LLVMValueRef tagVal)
    {
        int[] flatCodes = type.Members.Values.Select(i => i.Value).ToArray();
        var incomeBlock = _ctx.Builder.InsertBlock;
        var merge = _ctx.FunctionEntry.Parent.AppendBasicBlock("errorSetMerge");
        var switchInst = _ctx.Builder.BuildSwitch(tagVal,merge,(uint)flatCodes.Length);
        var bb = _ctx.FunctionEntry.Parent.AppendBasicBlock("onGood");
        _ctx.Builder.PositionAtEnd(bb);
        _ctx.Builder.BuildBr(merge);
        foreach (var code in flatCodes)
        {
           switchInst.AddCase(LLVMValueRef.CreateConstInt(_ctx.Context.Int32Type, (ulong)(-code), true), bb);
        }
        _ctx.Builder.PositionAtEnd(merge);
        var phi =  _ctx.Builder.BuildPhi(_ctx.Context.Int1Type, "isInSet");
        var one = LLVMValueRef.CreateConstInt(_ctx.Context.Int1Type, 1, false);
        var zero = LLVMValueRef.CreateConstInt(_ctx.Context.Int1Type, 0, false);
        phi.AddIncoming([one, zero], [bb, incomeBlock], 2);
        return phi;

    }

    private void EmitFallbackSwitch(AstSwitch astSwitch, TypedValue exprVal, LLVMBasicBlockRef defaultBlock,
        LLVMBasicBlockRef endBlock)
    {
        if (astSwitch.Cases.Count == 0)
        {
            _ctx.Builder.BuildBr(defaultBlock);
            return;
        }

        for (int i = 0; i < astSwitch.Cases.Count; i++)
        {
            var caseBlock = _ctx.FunctionEntry.Parent.AppendBasicBlock($"case.{i}");
            var nextBlock = i + 1 < astSwitch.Cases.Count
                ? _ctx.FunctionEntry.Parent.AppendBasicBlock($"switch.next.{i}")
                : defaultBlock;

            _ctx.CurrentLine = astSwitch.Cases[i].LineNumber;
            TypedValue cmp;
            using (_ctx.HeapControl.BeginTempScope())
            {
                var caseVal = new ExpressionDispatcher(_ctx).EmitExpression(astSwitch.Cases[i].ValueNode);
                cmp = BinaryOpGen.EmitBinary(_ctx, TokenType.EQEQ, exprVal, caseVal);
            }

            var condBool = TypeCaster.ImplicitCast(_ctx, cmp, BifyType.CreateBool(_ctx));

            _ctx.Builder.BuildCondBr(condBool.Value, caseBlock, nextBlock);
            LoopEmitter.EmitLoopBody(_ctx, caseBlock, endBlock, _ctx.LoopContext.ContinueBlock, endBlock,
                astSwitch.Cases[i].BlockNode);
            _ctx.Builder.PositionAtEnd(nextBlock);
        }
    }

    private static bool AreAllCasesConstantInts(AstSwitch astSwitch)
    {
        return astSwitch.Cases.All(switchCase => IsConstantIntLiteral(switchCase.ValueNode));
    }

    private static bool AreAllCasesCast(AstSwitch astSwitch)
    {
        return astSwitch.Cases.All(switchCase => switchCase.ValueNode is AstCast);
    }

    private static bool IsConstantIntLiteral(AstNode node) => node switch
    {
        AstInteger or AstBoolean => true,
        AstUnaryOperator { Token.Type: TokenType.SUB or TokenType.ADD, Operand: AstInteger } => true,
        _ => false
    };

    private LLVMValueRef CoerceSwitchConstant(LLVMValueRef caseVal, LLVMTypeRef expectedType, AstNode caseNode)
    {
        if (caseVal.IsAConstantInt.Handle == IntPtr.Zero)
            Fail("case value must be constant int", DiagnosticKind.TYPE, caseNode);

        if (caseVal.TypeOf == expectedType)
            return caseVal;

        return LLVMValueRef.CreateConstInt(expectedType, (ulong)caseVal.ConstIntSExt, false);
    }
}
