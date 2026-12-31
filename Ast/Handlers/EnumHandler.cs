using System.Collections.Generic;
using BifyLang.Exceptions;
using BifyLang.Lexer;

namespace BifyLang.Ast.Handlers
{
    internal class EnumHandler(AstBuilder builder, DeclarationHeader header) : TokenHandler(builder)
    {
        private readonly DeclarationHeader _header = header;

        public override void HandleToken(Token token)
        {
            bool isError = token.Type == TokenType.ERROR;
            bool isPoison = _header.NameNode.IsPoison || _header.TypeNode?.IsPoison == true;
            List<AstNode> members = [];

            Builder.TokenIndex = _header.BodyStartIndex;
            if (!Builder.IsAtEnd())
            {
                if (Builder.Peek().Type != TokenType.LCUR)
                {
                    Builder.Fail(
                        isError ? "expected '{' or ';'" : "missing enum body",
                        DiagnosticKind.SYNTAX,
                        Builder.PeekTokenOrNull() ?? Builder.GetPreviousToken()
                    );
                }

                List<Token> bodyTokens = Builder.GetBlockTokens();
                Builder.TokenIndex++;

                List<List<Token>> splitedTokens = TokensFormatter.SplitTokensByType(bodyTokens, TokenType.COMMA);
                members = BuildMembers(splitedTokens, ref isPoison);
            }
            else if (!isError || _header.ParentNodes is not { Length: > 0 })
            {
                Builder.Fail(
                    "missing enum body",
                    DiagnosticKind.SYNTAX,
                    Builder.PeekTokenOrNull() ?? Builder.GetPreviousToken()
                );
            }

            Builder.CurrentNode = new AstEnum(token, _header.NameNode, new AstBlock(members), _header.TypeNode, _header.FlagNode, _header.ParentNodes)
            {
                IsPoison = isPoison,
                IsError = isError,
            };
        }

        private List<AstNode> BuildMembers(List<List<Token>> splitedTokens, ref bool isPoison)
        {
            List<AstNode> members = [];
            foreach (List<Token> group in splitedTokens)
            {
                int beforeCount = Builder.Diagnostics.Diagnostics.Count;
                AstNode? node;
                try
                {
                    node = Builder.ParseTokens(group);
                }
                catch (BifyCompilationException)
                {
                    node = null;
                }

                if (node is AstIdentifier id)
                {
                    members.Add(new AstAssignment(id.Token, id, null));
                }
                else if (node is AstAssignmentOperator { Token.Type: TokenType.ASSIGN, IdentifierNode: AstIdentifier targetId } assignOp)
                {
                    if (assignOp.ValueNode.IsPoison)
                    {
                        isPoison = true;
                    }
                    members.Add(new AstAssignment(assignOp.Token, targetId, assignOp.ValueNode));
                }
                else
                {
                    if (Builder.Diagnostics.Diagnostics.Count == beforeCount && !group.Exists(t => t.Type == TokenType.POISON || t.IsPoison))
                    {
                        Builder.Error("invalid enum member", DiagnosticKind.SYNTAX, node?.Token ?? group[0]);
                    }
                    isPoison = true;
                    members.Add(new AstPoison(node?.Token ?? group[0]));
                }
            }

            return members;
        }
    }
}
