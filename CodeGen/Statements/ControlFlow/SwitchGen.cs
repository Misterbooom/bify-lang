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
            else if (exprVal.Type.Type.Kind == LLVMTypeKind.LLVMIntegerTypeKind && AreAllCasesConstantInts(astSwitch))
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
            else if (exprVal.Type is UnionType && exprVal.Value.TypeOf.Kind != LLVMTypeKind.LLVMPointerTypeKind)
            {
                var alloca = _ctx.BuildEntryAlloca(exprVal.Type.Type, "switch_subj");
                _ctx.Builder.BuildStore(exprVal.Value, alloca);
                _ctx.CurrentScope.Define("$switch_subj", alloca, exprVal.Type, isConstant: true);
                exprVal = new TypedValue(alloca, exprVal.Type);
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

        var cases = new (LLVMValueRef TagVal, LLVMBasicBlockRef Block, BifyType Type, string VarName)[astSwitch.Cases.Count];
        for (int i = 0; i < astSwitch.Cases.Count; i++)
        {
            _ctx.CurrentLine = astSwitch.Cases[i].LineNumber;
            var cast = (AstCast)astSwitch.Cases[i].ValueNode;
            var id = cast.ValueNode as AstIdentifier
                ?? Fail<AstIdentifier>("expected identifier in union pattern match", DiagnosticKind.SYNTAX, cast.ValueNode);

            var type = TypeResolver.Resolve(cast.TypeNode, _ctx);
            var tag = unionType.TypeToTag(type);
            if (tag == -1)
            {
                Fail($"type '{type.Name}' is not present in union '{unionType.Name}'", DiagnosticKind.TYPE,
                    cast.TypeNode);
            }

            var tagVal = LLVMValueRef.CreateConstInt(_ctx.Context.Int32Type, (ulong)tag, false);
            var caseBlock = _ctx.FunctionEntry.Parent.AppendBasicBlock($"case.{i}");
            cases[i] = (tagVal, caseBlock, type, id.Name);
        }

        var tagSlot = _ctx.Builder.BuildStructGEP2(unionType.Type, exprVal.Value, 0, "tagSlot");
        var val = _ctx.Builder.BuildLoad2(_ctx.Context.Int32Type, tagSlot, "tag");
        var switchInst = _ctx.Builder.BuildSwitch(val, defaultBlock, (uint)cases.Length);

        for (int i = 0; i < cases.Length; i++)
        {
            var (tagVal, caseBlock, type, varName) = cases[i];
            switchInst.AddCase(tagVal, caseBlock);

            _ctx.CurrentLine = astSwitch.Cases[i].LineNumber;
            _ctx.Builder.PositionAtEnd(caseBlock);
            using (_ctx.EnterLoop(endBlock, _ctx.LoopContext.ContinueBlock))
            using (_ctx.EnterScope())
            {
                var alloc = _ctx.BuildEntryAlloca(type.Type, varName);
                var payloadSlot = _ctx.Builder.BuildStructGEP2(unionType.Type, exprVal.Value, 1, "payloadSlot");
                var payload = _ctx.Builder.BuildLoad2(type.Type, payloadSlot, "payloadLoad");
                if (type.IsReference)
                    _ctx.HeapControl.BuildRetainStrong(payload);
                _ctx.Builder.BuildStore(payload, alloc);
                if (type is UnionType nestedUnion)
                    nestedUnion.Retain(_ctx, alloc);
                _ctx.CurrentScope.Define(varName, alloc, type, true);
                new StatementDispatcher(_ctx).EmitBlock((AstBlock)astSwitch.Cases[i].BlockNode);
            }
            _ctx.Builder.BranchIfUnterminated(endBlock);
        }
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
