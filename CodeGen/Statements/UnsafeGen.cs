using BifyLang.Ast;
using BifyLang.CodeGen.Core.Context;

namespace BifyLang.CodeGen.Statements;

public class UnsafeGen(CodeGenContext ctx) : CodeGenBase(ctx)
{
    public void EmitUnsafe(AstUnsafe unsafeNode)
    {
        using (_ctx.EnterScope())
        {
            _ctx.CurrentScope.IsUnsafe = true;
            new StatementDispatcher(_ctx).EmitBlock((AstBlock)unsafeNode.BodyNode);
        }
    }
}
