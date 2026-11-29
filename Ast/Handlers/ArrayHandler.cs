using System.Collections.Generic;
using BifyLang.Exceptions;
using BifyLang.Lexer;

namespace BifyLang.Ast.Handlers
{
    internal class ArrayHandler(AstBuilder builder):TokenHandler(builder)
    {
        public override void HandleToken(Token token)
        {
            Builder.CurrentNode = GetArrayNode(token);
        }
        public AstNode GetArrayNode(Token token)
        {
            Builder.TokenIndex -= 1;
            var tokensInBrackets = TokensFormatter.GetTokensBetween(
                Builder.Tokens,
                ref Builder.TokenIndex,
                TokenType.LBRACKET,
                TokenType.RBRACKET,
                Builder.Diagnostics,
                Builder.FilePath
            );

            List<List<Token>> splitedTokens = TokensFormatter.SplitTokensByType(Builder.GetConditionTokens(), TokenType.COMMA);
            bool isPoison = false;
            var args = BuildElements(splitedTokens, ref isPoison);

            Builder.TokenIndex++;
            return new AstArray(token, args);
        }

        public AstNode[] BuildElements(List<List<Token>> splitedTokens, ref bool isPoison)
        {
            List<AstNode> res = [];
            var elIndex = 0;
            foreach (var group in splitedTokens)
            {
                AstNode? buildedGroup = Builder.ParseTokens(group);
                if (buildedGroup == null)
                {

                    Builder.Error(
                        $"Argument #{elIndex + 1}: Invalid argument expression.",
                        DiagnosticKind.SYNTAX,
                        group[0]
                    );
                    continue;
                }
                res.Add(buildedGroup);
                elIndex++;
            }

            return res.ToArray();
        }
    }
}
