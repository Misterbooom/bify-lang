using System.Linq;
using BifyLang.Ast;
using BifyLang.CodeGen.Core.Context;
using BifyLang.CodeGen.Core.Emitters;
using BifyLang.CodeGen.Core.Types.Data;
using BifyLang.Exceptions;

namespace BifyLang.CodeGen.Expressions;

public class ArrayGen(CodeGenContext ctx):CodeGenBase(ctx)
{
    public TypedValue EmitArray(AstArray arrayNode)
    {
        var elements = ResolveElements(arrayNode.Arguments);
        ValidateElements(elements, arrayNode);

        return default;
    }

    private void ValidateElements(TypedValue[] arr, AstNode fallbackNode)
    {
        if (arr.Length == 0)
        {
            return;
        }
        var targetType = arr[0].Type;
        if (arr.Any(i => i.Type != targetType))
        {
            Fail("array elements must have the same type", DiagnosticKind.TYPE, fallbackNode);
        }
    }
    private TypedValue[] ResolveElements(AstNode[] arguments)
    {
        TypedValue[] elements = new TypedValue[arguments.Length];
        var dispatcher = new ExpressionDispatcher(ctx);
        var i = 0;
        foreach (var astNode in arguments)
        {
            var value = dispatcher.EmitExpression(astNode);
            elements[i] = value;
            i++;
        }

        return elements;
    }
}
