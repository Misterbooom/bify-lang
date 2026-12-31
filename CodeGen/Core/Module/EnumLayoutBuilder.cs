#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using BifyLang.Ast;
using BifyLang.CodeGen.Core.Class;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.CodeGen.Core.Types.Service;
using BifyLang.Exceptions;
using BifyLang.Lexer;

namespace BifyLang.CodeGen.Core.Module;

public class EnumLayoutBuilder(CodeGenContext ctx) : LayoutBuilder(ctx)
{
    private enum VisitState
    {
        VISITING,
        VISITED
    }

    private readonly List<(EnumType? Type, AstEnum EnumNode, ModuleInfo Module)> _built = [];
    private int _errorTag = 1;

    public override void Declare(ModuleInfo[] modules)
    {
        var enums = modules.SelectMany(
            module => module.ModuleNode.ChildNodes.OfType<AstEnum>(),
            (module, enumNode) => (module, enumNode));
        _built.Clear();

        foreach (var (module, enumNode) in enums)
        {
            try
            {
                _built.Add((DeclareEnum(module, enumNode), enumNode, module));
            }
            catch (BifyCompilationException)
            {
                _built.Add((null, enumNode, module));
            }
        }
    }

    public override void Build(ModuleInfo[] modules)
    {
        Dictionary<string, (EnumType Type, AstEnum EnumNode, ModuleInfo Module)> byFullName = [];
        foreach (var (type, enumNode, module) in _built)
        {
            if (type != null)
                byFullName.TryAdd(type.FullName, (type, enumNode, module));
        }

        Dictionary<string, VisitState> states = [];
        foreach (var (type, enumNode, module) in _built)
        {
            if (type == null) continue;
            if (type.IsError)
            {
                BuildError(type, enumNode, module, byFullName, states);
                continue;
            }

            using (_ctx.EnterModule(module.ModuleContext))
            {
                ProcessMembers(type, enumNode);
            }
        }
    }

    private void BuildError(
        EnumType enumType,
        AstEnum enumNode,
        ModuleInfo module,
        Dictionary<string, (EnumType Type, AstEnum EnumNode, ModuleInfo Module)> byFullName,
        Dictionary<string, VisitState> states)
    {
        if (states.TryGetValue(enumType.FullName, out var state))
        {
            if (state == VisitState.VISITED)
                return;
            if (state == VisitState.VISITING)
            {
                Error($"circular error inheritance detected at '{enumType.Name}'",
                    DiagnosticKind.CIRCULAR_INHERITANCE, enumNode);
                return;
            }
        }

        states[enumType.FullName] = VisitState.VISITING;

        using (_ctx.EnterModule(module.ModuleContext))
        {
            foreach (var parentNode in enumNode.ParentNodes)
            {
                if (parentNode.IsPoison)
                    continue;

                BifyType resolved;
                try
                {
                    resolved = TypeResolver.Resolve(parentNode, _ctx);
                }
                catch (BifyCompilationException)
                {
                    continue;
                }

                if (resolved is not EnumType { IsError: true } parentError)
                {
                    Error($"error '{enumType.Name}' cannot inherit from non-error type '{resolved.Name}'",
                        DiagnosticKind.TYPE, parentNode);
                    continue;
                }

                if (states.TryGetValue(parentError.FullName, out var parentState) &&
                    parentState == VisitState.VISITING)
                {
                    Error($"circular error inheritance detected at '{enumType.Name}'",
                        DiagnosticKind.CIRCULAR_INHERITANCE, parentNode);
                    continue;
                }

                if (byFullName.TryGetValue(parentError.FullName, out var parentEntry))
                {
                    BuildError(parentEntry.Type, parentEntry.EnumNode, parentEntry.Module, byFullName, states);
                }

                enumType.ParentErrors.Add(parentError);
                foreach (var i in parentError.ParentErrors)
                    enumType.ParentErrors.Add(i);

                foreach (var (memberName, member) in parentError.Members)
                {
                    if (enumType.Members.TryGetValue(memberName, out var existing))
                    {
                        if (existing.IsPoison ||  member.IsPoison)
                            continue;
                        if (existing.Value != member.Value)
                        {
                            Error($"duplicate member '{memberName}' in error '{enumType.Name}'",
                                DiagnosticKind.NAME, parentNode);
                        }
                        continue;
                    }

                    enumType.Members.Add(memberName, member);
                }
            }

            ProcessMembers(enumType, enumNode);
        }

        states[enumType.FullName] = VisitState.VISITED;
    }

    private EnumType DeclareEnum(ModuleInfo module, AstEnum enumNode)
    {
        using (_ctx.EnterModule(module.ModuleContext))
        {
            if (enumNode.NameNode.IsPoison)
                AbortPoison();

            var rawName = enumNode.NameNode.Token.Value;
            var mangledName = NameMangler.GenerateTypeName(module.Name, rawName);

            if (!enumNode.IsError && enumNode.ParentNode != null)
            {
                _ctx.TypeRegistry.RegisterPoison(mangledName);
                return Fail<EnumType>("enums cannot inherit from other types", DiagnosticKind.TYPE,
                    enumNode.ParentNode);
            }

            var flags = MemberResolver.ResolveTypeFlags(_ctx, enumNode);

            if (_ctx.TypeRegistry.TryGetType(mangledName, out _))
            {
                Error($"type '{rawName}' already exists in module '{module.Name}'", DiagnosticKind.NAME,
                    enumNode.NameNode);
            }

            var enumType = new EnumType(rawName, mangledName, _ctx.Context.Int32Type, module.Name)
            {
                Flags = flags,
                IsError = enumNode.IsError,
            };

            _ctx.TypeRegistry.Register(mangledName, enumType);
            return enumType;
        }
    }

    private void ProcessMembers(EnumType enumType, AstEnum enumNode)
    {
        if (enumNode.BodyNode is not AstBlock block)
            return;

        int nextValue = enumNode.IsError ? _errorTag : 0;

        foreach (var child in block.ChildNodes)
        {
            if (child.IsPoison)
                continue;

            if (child is not AstAssignment assignment || assignment.Left is not AstIdentifier id || id.IsPoison)
                continue;

            _ctx.CurrentLine = assignment.LineNumber;
            string name = id.Name;

            if (enumType.Members.ContainsKey(name))
            {
                Error($"duplicate member '{name}' in enum '{enumType.Name}'", DiagnosticKind.NAME, assignment);
                continue;
            }

            int memberValue;
            if (assignment.Right == null)
            {
                memberValue = nextValue;
                nextValue = memberValue + 1;
            }
            else if (assignment.Right.IsPoison)
            {
                enumType.Members.Add(name, new EnumMember(name, 0, IsPoison: true));
                continue;
            }
            else
            {
                try
                {
                    if (enumType.IsError)
                    {
                        Error($"cannot assign value to error", DiagnosticKind.TYPE, assignment.Right);
                        enumType.Members.Add(name, new EnumMember(name, 0, IsPoison: true));
                        continue;
                    }

                    if (!TryEvaluateConstant(assignment.Right, enumType, out memberValue))
                    {
                        Error($"enum member '{name}' value must be a constant integer", DiagnosticKind.TYPE,
                            assignment.Right);
                        enumType.Members.Add(name, new EnumMember(name, 0, IsPoison: true));
                        continue;
                    }
                }
                catch (BifyCompilationException)
                {
                    enumType.Members.Add(name, new EnumMember(name, 0, IsPoison: true));
                    continue;
                }

                nextValue = unchecked(memberValue + 1);
            }

            enumType.Members.Add(name, new EnumMember(name, memberValue));
        }

        if (enumType.IsError)
            _errorTag = nextValue;
    }

    private bool TryEvaluateConstant(AstNode valueNode, EnumType enumType, out int result)
    {
        result = 0;

        switch (valueNode)
        {
            case AstInteger intNode:
                result = unchecked((int)Convert.ToInt64(intNode.Value));
                return true;

            case AstUnaryOperator unary when unary.IsPrefix:
                if (!TryEvaluateConstant(unary.Operand, enumType, out int operand))
                    return false;

                switch (unary.Token.Type)
                {
                    case TokenType.ADD:
                        result = operand;
                        return true;
                    case TokenType.SUB:
                        result = unchecked(-operand);
                        return true;
                    case TokenType.BIT_NOT or TokenType.BITNOT or TokenType.BIT_NEG:
                        result = ~operand;
                        return true;
                    default:
                        return false;
                }

            case AstBinaryOp binary:
                if (!TryEvaluateConstant(binary.Left, enumType, out int left) ||
                    !TryEvaluateConstant(binary.Right, enumType, out int right))
                    return false;

                switch (binary.Token.Type)
                {
                    case TokenType.ADD:
                        result = unchecked(left + right);
                        return true;
                    case TokenType.SUB:
                        result = unchecked(left - right);
                        return true;
                    case TokenType.MUL:
                        result = unchecked(left * right);
                        return true;
                    case TokenType.DIV:
                        if (right == 0)
                            return false;
                        result = left / right;
                        return true;
                    case TokenType.MOD:
                        if (right == 0)
                            return false;
                        result = left % right;
                        return true;
                    case TokenType.LSHIFT:
                        result = left << right;
                        return true;
                    case TokenType.RSHIFT:
                        result = left >> right;
                        return true;
                    case TokenType.BIT_AND or TokenType.BITAND:
                        result = left & right;
                        return true;
                    case TokenType.BIT_OR or TokenType.BITOR or TokenType.UNION:
                        result = left | right;
                        return true;
                    case TokenType.BIT_XOR or TokenType.BITXOR:
                        result = left ^ right;
                        return true;
                    default:
                        return false;
                }

            case AstIdentifier id:
                if (!enumType.Members.TryGetValue(id.Name, out var localMember))
                    return false;
                if (localMember.IsPoison)
                    AbortPoison();
                result = localMember.Value;
                return true;
            default:
                return false;
        }
    }
}
