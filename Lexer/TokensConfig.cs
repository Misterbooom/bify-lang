using System.Collections.Generic;

namespace BifyLang.Lexer
{
    public static class TokenConfig
    {
        public static readonly Dictionary<string, TokenType> MultiCharTokens = new()
        {
            { "if", TokenType.IF },
            { "ref", TokenType.REF },
            { "for", TokenType.FOR },
            { "else", TokenType.ELSE },
            { "while", TokenType.WHILE },
            { "break", TokenType.BREAK },
            { "continue", TokenType.CONTINUE },
            { "try", TokenType.TRY },
            { "catch", TokenType.CATCH },
            { "error", TokenType.ERROR },
            { "return", TokenType.RETURN },
            { "<=", TokenType.LTEQ },
            { ">=", TokenType.GTEQ },
            { "+=", TokenType.ADDE },
            { "-=", TokenType.SUBE },
            { "*=", TokenType.MULE },
            { "/=", TokenType.DIVE },
            { "//=", TokenType.FLOORDIVE },
            { "**=", TokenType.POWE },
            { "==", TokenType.EQ },
            { "--", TokenType.DECREMENT },
            { "++", TokenType.INCREMENT },
            { "!=", TokenType.NEQ },
            { "&&", TokenType.AND },
            { "||", TokenType.OR },
            { "//", TokenType.COMMENT },
            { "new", TokenType.NEW },
            { "const", TokenType.CONST },
            { "constructor", TokenType.CONSTRUCTOR },
            { "destructor", TokenType.DESTRUCTOR },
            { "class", TokenType.CLASS },
            { "switch", TokenType.SWITCH },
            { "case", TokenType.CASE },
            { "default", TokenType.DEFAULT },
            { "unsafe", TokenType.UNSAFE },
            { "import", TokenType.IMPORT },
            { "val", TokenType.VAL },
            { "mut", TokenType.MUT },
            { "as", TokenType.AS },
            { "is", TokenType.IS },
            { "func", TokenType.FUNCTION },
            { "->", TokenType.ARROW },
            { "...", TokenType.VARIADIC },
            { "struct", TokenType.STRUCT },
            { "enum", TokenType.ENUM }
        };

        public static readonly Dictionary<char, TokenType> SingleCharTokens = new()
        {
            { '=', TokenType.ASSIGN },
            { ';', TokenType.SEMICOLON },
            { ',', TokenType.COMMA },
            { '(', TokenType.LPAREN },
            { ')', TokenType.RPAREN },
            { '[', TokenType.LBRACKET },
            { ']', TokenType.RBRACKET },
            { '{', TokenType.LCUR },
            { '}', TokenType.RCUR },


            { ':', TokenType.COLON },
            { '.', TokenType.DOT },
            { '+', TokenType.ADD },
            { '-', TokenType.SUB },
            { '*', TokenType.MUL },
            { '/', TokenType.DIV },
            { '%', TokenType.MOD },
            { '<', TokenType.LT },
            { '>', TokenType.GT },
            { '|', TokenType.UNION },
            { '!', TokenType.NOT },
        };

        public static readonly Dictionary<string, TokenType> BinaryOperators = new()
        {
            { "+", TokenType.ADD },
            { "-", TokenType.SUB },
            { "*", TokenType.MUL },
            { "/", TokenType.DIV },
            { "//", TokenType.FLOORDIV },
            { "%", TokenType.MOD },
            { "<<", TokenType.LSHIFT },
            { ">>", TokenType.RSHIFT },
            { "&", TokenType.BIT_AND },
            { "|", TokenType.BIT_OR },
            { "^", TokenType.BIT_XOR },
            { "==", TokenType.EQ },
            { "!=", TokenType.NEQ },
            { "<", TokenType.LT },
            { ">", TokenType.GT },
            { "<=", TokenType.LTEQ },
            { ">=", TokenType.GTEQ },
            { "&&", TokenType.AND },
            { "||", TokenType.OR },
            { "!", TokenType.NOT },
            { "as", TokenType.AS },
            { "is", TokenType.IS },
            { "catch", TokenType.CATCH },

            { ",", TokenType.COMMA },
            //{ ".", TokenType.DOT },
        };

        public static readonly Dictionary<string, TokenType> ComparisonOperators = new()
        {
            { "==", TokenType.EQ },
            { "!=", TokenType.NEQ },
        };

        public static readonly Dictionary<string, TokenType> AssignmentOperators = new()
        {
            { "=", TokenType.ASSIGN },
            { "+=", TokenType.ADDE },
            { "-=", TokenType.SUBE },
            { "*=", TokenType.MULE },
            { "/=", TokenType.DIVE },
            { "//=", TokenType.FLOORDIVE },
            { "**=", TokenType.POWE },
        };
    }
}
