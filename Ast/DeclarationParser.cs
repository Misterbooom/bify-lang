using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.XPath;
using BifyLang.Exceptions;
using BifyLang.Lexer;
using BifyLang.Parser;

namespace BifyLang.Ast;

internal class DeclarationParser(AstBuilder builder)
{
    private readonly AstBuilder _builder = builder;

    private static Dictionary<TokenType, DeclarationKind> _kindMap = new()
    {
        { TokenType.VAL, DeclarationKind.VARIABLE },
        { TokenType.MUT, DeclarationKind.VARIABLE },
        { TokenType.FUNCTION, DeclarationKind.FUNCTION },
        { TokenType.CLASS, DeclarationKind.CLASS },
        { TokenType.ERROR, DeclarationKind.ERROR },
        { TokenType.STRUCT, DeclarationKind.STRUCT },
        { TokenType.ENUM, DeclarationKind.ENUM },
        { TokenType.CONSTRUCTOR, DeclarationKind.FUNCTION },
        { TokenType.DESTRUCTOR, DeclarationKind.FUNCTION },
    };

    public bool TryParseDeclaration(out DeclarationHeader header)
    {
        header = default;
        List<Token> tokens = _builder.Tokens;
        int i = _builder.TokenIndex;

        List<AstNode> flags = CollectFlags(tokens, ref i);
        if (i >= tokens.Count)
            return false;

        Token keyToken = tokens[i];
        if (!IsDeclarationKeyword(keyToken.Type))
            return false;

        i++;

        if (keyToken.Type is TokenType.CONSTRUCTOR or TokenType.DESTRUCTOR)
            return TryBuildCtorOrDtor(tokens, i, keyToken, flags, out header);

        DeclarationKind kind = _kindMap[keyToken.Type];
        BifyDebug.Log("Find kind: " + kind);
        if (kind == DeclarationKind.VARIABLE)
        {
            flags.Add(new AstIdentifier(keyToken, keyToken.Value));
        }

        AstIdentifier nameNode = ParseName(tokens, ref i);
        // AstNode typeNode = kind == DeclarationKind.Variable
        //     ?
        //     : ;
        int endIndex;
        int bodyStartIndex;
        AstNode? typeNode = null;
        AstNode[]? parentNodes = null;
        switch (kind)
        {
            case DeclarationKind.VARIABLE:
                typeNode = ParseVariableType(tokens, ref i, keyToken, out endIndex, out bodyStartIndex);
                break;
            case DeclarationKind.FUNCTION:
                typeNode = ParseFunctionType(tokens, ref i, keyToken, out endIndex, out bodyStartIndex);
                break;
            case DeclarationKind.CLASS or DeclarationKind.STRUCT or DeclarationKind.ENUM:
                typeNode = ParseParent(tokens, ref i, keyToken, out endIndex, out bodyStartIndex);
                break;
            case DeclarationKind.ERROR:
                parentNodes = ParseErrorParents(tokens, ref i, out endIndex, out bodyStartIndex);
                break;
            default:
                throw new InvalidOperationException("Unexpected declaration kind.");
        }
        header = new DeclarationHeader
        {
            Kind = kind,
            FlagNode = CreateFlagNode(flags, keyToken),
            NameNode = nameNode,
            TypeNode = typeNode,
            ParentNodes = parentNodes,
            IsCtorOrDtor = false,
            EndIndex = endIndex,
            BodyStartIndex = bodyStartIndex
        };
        return true;
    }

    private static List<AstNode> CollectFlags(List<Token> tokens, ref int i)
    {
        List<AstNode> flags = [];
        while (i < tokens.Count && tokens[i].Type is TokenType.IDENTIFIER or TokenType.UNSAFE or TokenType.REF)
        {
            Token flagTok = tokens[i++];
            flags.Add(new AstIdentifier(flagTok, flagTok.Value));
        }

        return flags;
    }

    private static AstFlag CreateFlagNode(List<AstNode> flags, Token fallbackToken) =>
        new(flags.Count > 0 ? flags[0].Token : fallbackToken, flags);

    private static bool IsDeclarationKeyword(TokenType type) =>
        _kindMap.ContainsKey(type);

    private bool TryBuildCtorOrDtor(
        List<Token> tokens, int i, Token ctorToken, List<AstNode> flags, out DeclarationHeader header)
    {
        if (i >= tokens.Count || tokens[i].Type != TokenType.LPAREN)
        {
            _builder.Fail(
                $"expected '(' after '{ctorToken.Value}'",
                DiagnosticKind.SYNTAX,
                i < tokens.Count ? tokens[i] : ctorToken
            );
        }

        int closeParen = FindClosing(tokens, i, TokenType.LPAREN, TokenType.RPAREN);
        if (closeParen < 0)
        {
            _builder.Fail($"expected ')' after '{ctorToken.Value}' params", DiagnosticKind.SYNTAX, tokens[i]);
        }

        header = new DeclarationHeader
        {
            Kind = DeclarationKind.FUNCTION,
            FlagNode = CreateFlagNode(flags, ctorToken),
            NameNode = new AstIdentifier(ctorToken, ctorToken.Value),
            TypeNode = CreateVoidType(ctorToken),
            IsCtorOrDtor = true,
            EndIndex = i,
            BodyStartIndex = closeParen + 1
        };
        return true;
    }

    private AstIdentifier ParseName(List<Token> tokens, ref int i)
    {
        if (i < tokens.Count && tokens[i].Type == TokenType.IDENTIFIER)
        {
            Token nameToken = tokens[i++];
            return new AstIdentifier(nameToken, nameToken.Value);
        }

        Token? unexpected = i < tokens.Count ? tokens[i] : null;
        if (unexpected?.Type != TokenType.POISON)
        {
            _builder.Error(unexpected is null
                ? "expected declaration name"
                : $"expected identifier, found '{unexpected.Value}'");
        }

        Token poison = unexpected ?? new Token(TokenType.POISON, "unknown");
        return new AstIdentifier(poison, string.Empty) { IsPoison = true };
    }

    private AstNode ParseVariableType(
        List<Token> tokens, ref int i, Token fallbackToken, out int endIndex, out int bodyStartIndex)
    {
        AstNode typeNode = CreateVoidType(fallbackToken);

        if (i < tokens.Count && tokens[i].Type == TokenType.COLON)
        {
            Token colonTok = tokens[i++];
            typeNode = ParseType(_builder, tokens, ref i, colonTok, "expected type after ':'");
        }

        endIndex = i;
        bodyStartIndex = -1;
        return typeNode;
    }

    private AstNode? ParseParent(List<Token> tokens, ref int i, Token fallbackToken, out int endIndex,
        out int bodyStartIndex)
    {
        if (i < tokens.Count && tokens[i].Type == TokenType.COLON)
        {
            endIndex = i;

            List<Token> parentTokens = TokensFormatter.GetTokensBetween(tokens, ref i, TokenType.COLON, TokenType.LCUR);
            try
            {
                AstNode parent = _builder.ParseTokens(parentTokens);
                bodyStartIndex = i;
                return parent;
            }
            catch (BifyCompilationException)
            {
                bodyStartIndex = -1;
                return new AstPoison(fallbackToken);
            }
        }

        endIndex = i;
        bodyStartIndex = i;
        return null;
    }

    private AstNode[]? ParseErrorParents(List<Token> tokens, ref int i, out int endIndex, out int bodyStartIndex)
    {
        endIndex = i;
        if (i >= tokens.Count || tokens[i].Type != TokenType.COLON)
        {
            bodyStartIndex = i;
            return null;
        }

        Token colonTok = tokens[i++];
        List<Token> parentTokens = TokensFormatter.GetTokensUntil(tokens, ref i, TokenType.LCUR);
        bodyStartIndex = i;

        List<List<Token>> splitedTokens = TokensFormatter.SplitTokensByType(parentTokens, TokenType.COMMA);
        if (splitedTokens.Count == 0 || parentTokens.Count(t => t.Type == TokenType.COMMA) != splitedTokens.Count - 1)
        {
            _builder.Error("expected error type in parent list", DiagnosticKind.SYNTAX, colonTok);
            return [new AstPoison(colonTok)];
        }

        return splitedTokens.Select(group =>
        {
            try
            {
                return _builder.ParseTokens(group) ?? new AstPoison(group[0]);
            }
            catch (BifyCompilationException)
            {
                return new AstPoison(group[0]);
            }
        }).ToArray();
    }

    private AstNode ParseFunctionType(
        List<Token> tokens, ref int i, Token fallbackToken, out int endIndex, out int bodyStartIndex)
    {
        if (i < tokens.Count && tokens[i].Type == TokenType.LPAREN)
        {
            endIndex = i;
            int closeParen = FindClosing(tokens, i, TokenType.LPAREN, TokenType.RPAREN);
            if (closeParen >= 0)
                i = closeParen + 1;
            else
                i++;
        }
        else
        {
            _builder.Error(
                "expected '(' after function name",
                DiagnosticKind.SYNTAX,
                i < tokens.Count ? tokens[i] : fallbackToken
            );
            endIndex = i;
        }

        AstNode typeNode = CreateVoidType(fallbackToken);

        if (i < tokens.Count && tokens[i].Type is TokenType.ARROW or TokenType.COLON)
        {
            Token arrowTok = tokens[i++];
            typeNode = ParseType(_builder, tokens, ref i, arrowTok, $"expected return type after '{arrowTok.Value}'");
            if (i < tokens.Count && tokens[i].Type != TokenType.LCUR)
            {
                _builder.Error($"unexpected token '{tokens[i].Value}' in type annotation", DiagnosticKind.SYNTAX,
                    tokens[i]);
                while (i < tokens.Count && tokens[i].Type != TokenType.LCUR)
                    i++;
            }
        }

        bodyStartIndex = i;
        return typeNode;
    }

    public static AstNode ParseType(AstBuilder builder, Token anchorToken, string emptyMessage) =>
        ParseType(builder, builder.Tokens, ref builder.TokenIndex, anchorToken, emptyMessage);

    public static AstNode ParseType(
        AstBuilder builder, List<Token> tokens, ref int i, Token anchorToken, string emptyMessage)
    {
        AstNode first = ParseSingleType(builder, tokens, ref i, anchorToken, emptyMessage);
        if (i >= tokens.Count || tokens[i].Type != TokenType.UNION)
            return first;

        Token unionTok = tokens[i];
        List<AstNode> parts = [first];
        while (i < tokens.Count && tokens[i].Type == TokenType.UNION)
        {
            Token barTok = tokens[i++];
            parts.Add(ParseSingleType(builder, tokens, ref i, barTok, "expected type after '|'"));
        }

        return new AstUnionType(unionTok, parts.ToArray());
    }

    private static AstNode ParseSingleType(AstBuilder builder, List<Token> tokens, ref int i, Token anchorToken,
        string emptyMessage)
    {
        if (i >= tokens.Count || tokens[i].Type is TokenType.ASSIGN or TokenType.SEMICOLON or TokenType.LCUR
                or TokenType.RPAREN or TokenType.COMMA)
        {
            builder.Error(emptyMessage, DiagnosticKind.SYNTAX, anchorToken);
            return new AstPoison(anchorToken);
        }

        if (tokens[i].Type == TokenType.POISON)
        {
            return new AstPoison(tokens[i++]);
        }

        if (tokens[i].Type == TokenType.LPAREN)
        {
            Token openParen = tokens[i++];
            var nested = ParseType(builder, tokens, ref i, openParen, "expected type after '('");
            if (i >= tokens.Count || tokens[i].Type != TokenType.RPAREN)
            {
                builder.Error($"expected ')' in type annotation", DiagnosticKind.SYNTAX, openParen);
                return new AstPoison(openParen);
            }

            i++;
            return ParsePostfixTypes(builder, tokens, ref i, nested);
        }

        if (tokens[i].Type != TokenType.IDENTIFIER)
        {
            Token unexpected = tokens[i];
            builder.Error("invalid type annotation", DiagnosticKind.SYNTAX, unexpected);
            return new AstPoison(unexpected);
        }

        Token baseTok = tokens[i++];
        AstNode typeNode = new AstIdentifier(baseTok, baseTok.Value);
        while (i < tokens.Count && tokens[i].Type == TokenType.DOT)
        {
            Token dotTok = tokens[i++];
            if (i >= tokens.Count || tokens[i].Type != TokenType.IDENTIFIER)
            {
                Token errTok = i < tokens.Count ? tokens[i] : dotTok;
                builder.Error("invalid type annotation", DiagnosticKind.SYNTAX, errTok);
                return new AstPoison(errTok);
            }

            Token memberTok = tokens[i++];
            typeNode = new AstMemberAccess(dotTok, typeNode, new AstIdentifier(memberTok, memberTok.Value));
        }

        return ParsePostfixTypes(builder, tokens, ref i, typeNode);
    }

    public static AstNode ParsePostfixTypes(AstBuilder builder, List<Token> tokens, ref int i, AstNode typeNode)
    {
        while (i < tokens.Count)
        {
            Token tok = tokens[i];
            if (tok.Type is TokenType.MUL or TokenType.POINTER)
            {
                Token ptrTok = new(TokenType.POINTER, "*") { Line = tok.Line, Column = tok.Column };
                typeNode = new AstUnaryOperator(ptrTok, typeNode, true);
                i++;
            }
            else if (tok.Type == TokenType.LBRACKET)
            {
                int closeIdx = FindClosing(tokens, i, TokenType.LBRACKET, TokenType.RBRACKET);
                if (closeIdx < 0)
                {
                    builder.Error("expected ']' in array type", DiagnosticKind.SYNTAX, tok);
                    return new AstPoison(tok);
                }

                List<Token> innerTokens = tokens[(i + 1)..closeIdx];
                AstNode? indexNode = innerTokens.Count > 0 ? builder.ParseTokens(innerTokens) : null;
                typeNode = new AstIndexOperator(indexNode, typeNode);
                i = closeIdx + 1;
            }
            else
            {
                break;
            }
        }

        return typeNode;
    }

    private static AstIdentifier CreateVoidType(Token refToken)
    {
        Token voidTok = new(TokenType.IDENTIFIER, "void")
        {
            Line = refToken.Line,
            Column = refToken.Column
        };
        return new AstIdentifier(voidTok, "void");
    }

    private static int FindClosing(List<Token> tokens, int openIndex, TokenType open, TokenType close)
    {
        int depth = 0;
        for (int i = openIndex; i < tokens.Count; i++)
        {
            if (tokens[i].Type == open) depth++;
            else if (tokens[i].Type == close && --depth == 0) return i;
        }

        return -1;
    }
}
