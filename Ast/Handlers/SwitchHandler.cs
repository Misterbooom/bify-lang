#nullable enable
using System.Collections.Generic;
using System.Linq;
using BifyLang.Ast.Validators;
using BifyLang.Exceptions;
using BifyLang.Lexer;

namespace BifyLang.Ast.Handlers;

internal class SwitchHandler(AstBuilder builder) : TokenHandler(builder)
{
    public override void HandleToken(Token token)
    {
        if (Builder.GetNextToken()?.Type != TokenType.LPAREN)
        {
            Builder.Fail("expected '(' after 'switch'", DiagnosticKind.SYNTAX, Builder.GetNextToken() ?? token);
        }

        List<Token> conditionTokens = Builder.GetConditionTokens();
        AstNode? expressionNode = conditionTokens.Count > 0 ? Builder.ParseTokens(conditionTokens) : null;
        if (expressionNode == null)
        {
            SwitchValidator.Validate(Builder, new AstSwitch(token, null!));
            return;
        }

        if (Builder.GetNextToken()?.Type != TokenType.LCUR)
        {
            Builder.Fail("missing switch body", DiagnosticKind.SYNTAX, Builder.GetNextToken() ?? token);
        }

        List<Token> bodyTokens = Builder.GetBlockTokens();
        List<AstCase> cases = [];
        AstDefault? defaultNode = null;

        int i = 0;
        while (i < bodyTokens.Count)
        {
            Token current = bodyTokens[i];
            if (current.Type == TokenType.CASE)
            {
                cases.Add(ParseCase(bodyTokens, ref i));
            }
            else if (current.Type == TokenType.DEFAULT)
            {
                if (defaultNode != null)
                {
                    SwitchValidator.ThrowMultipleDefaultError(Builder, current);
                }

                defaultNode = ParseDefault(bodyTokens, ref i);
            }
            else if (current.Type is TokenType.EOL or TokenType.SEMICOLON)
            {
                i++;
            }
            else
            {
                SwitchValidator.ThrowInvalidSwitchBodyToken(Builder, current);
            }
        }

        AstSwitch astSwitch = new(token, expressionNode, cases, defaultNode!);
        SwitchValidator.Validate(Builder, astSwitch);

        Builder.CurrentNode = astSwitch;
        Builder.TokenIndex++;
    }

    private AstCase ParseCase(List<Token> bodyTokens, ref int i)
    {
        Token caseToken = bodyTokens[i++];
        AstNode valueNode = ParseCaseValue(bodyTokens, ref i, caseToken);
        AstBlock caseBlock = ParseBranchBody(bodyTokens, ref i);
        return new AstCase(caseToken, valueNode, caseBlock);
    }

    private AstDefault ParseDefault(List<Token> bodyTokens, ref int i)
    {
        Token defaultToken = bodyTokens[i++];
        if (i < bodyTokens.Count && bodyTokens[i].Type == TokenType.COLON)
        {
            i++;
        }

        AstBlock defaultBlock = ParseBranchBody(bodyTokens, ref i);
        return new AstDefault(defaultToken, defaultBlock);
    }

    private AstNode ParseCaseValue(List<Token> bodyTokens, ref int i, Token caseToken)
    {
        List<Token> valueTokens = TokensFormatter.GetTokensUntil(
            bodyTokens, ref i, TokenType.COLON, TokenType.EOL, TokenType.LCUR);

        if (i < bodyTokens.Count && bodyTokens[i].Type == TokenType.COLON)
        {
            i++;
        }

        int asIndex = valueTokens.FindIndex(i => i.Type == TokenType.AS);
        if (asIndex != -1)
        {
            var splitted = TokensFormatter.SplitTokensByType(valueTokens, TokenType.AS);
            var asToken = valueTokens[asIndex];

            if (splitted.Count != 2 && splitted[1].Count != 1 && splitted[1][0].Type != TokenType.IDENTIFIER)
            {
                Builder.Fail("invalid syntax", DiagnosticKind.SYNTAX, asToken);
            }

            var type = DeclarationParser.ParseType(new AstBuilder(splitted[0], false), asToken, "expected type in case value");
            var id = new AstIdentifier(splitted[1][0], splitted[1][0].Value);
            return new AstCast(asToken, type, id);

        }

        AstNode? valueNode = valueTokens.Count > 0 ? Builder.ParseTokens(valueTokens) : null;
        if (valueNode == null)
        {
            Builder.Fail("expected expression after 'case'", DiagnosticKind.SYNTAX, caseToken);
        }

        return valueNode;
    }

    private AstBlock ParseBranchBody(List<Token> bodyTokens, ref int i)
    {
        while (i < bodyTokens.Count && bodyTokens[i].Type == TokenType.EOL)
        {
            i++;
        }

        List<Token> branchTokens;
        if (i < bodyTokens.Count && bodyTokens[i].Type == TokenType.LCUR)
        {
            branchTokens = TokensFormatter.GetTokensBetween(
                bodyTokens,
                ref i,
                TokenType.LCUR,
                TokenType.RCUR,
                Builder.Diagnostics,
                Builder.FilePath
            );
            i++;
        }
        else
        {
            branchTokens = TokensFormatter.GetTokensUntil(bodyTokens, ref i, TokenType.CASE, TokenType.DEFAULT);
        }

        return Builder.ParseBlock(branchTokens);
    }
}
