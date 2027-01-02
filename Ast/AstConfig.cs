using System.Collections.Generic;
using BifyLang.Lexer;

namespace BifyLang.Ast
{
    public static class AstConfig
    {
        public static readonly Dictionary<TokenType, int> Precedence = new()
        {
            { TokenType.LPAREN,    0 },
            { TokenType.RPAREN,    0 },
            { TokenType.COMMA,     0 },
            { TokenType.RANGE,     0 },

            { TokenType.INCREMENT, 15 },
            { TokenType.DECREMENT, 15 },

            { TokenType.AS,        14 },
            { TokenType.CATCH,     14 },

            { TokenType.POW,       13 },

            { TokenType.MUL,       12 },
            { TokenType.DIV,       12 },
            { TokenType.FLOORDIV,  12 },
            { TokenType.MOD,       12 },

            { TokenType.ADD,       11 },
            { TokenType.SUB,       11 },

            { TokenType.BITAND,    10 },
            { TokenType.BITXOR,    9 },
            { TokenType.BITOR,     8 },

            { TokenType.GT,        7 },
            { TokenType.LT,        7 },
            { TokenType.GTEQ,      7 },
            { TokenType.LTEQ,      7 },
            { TokenType.IS,        7 },

            { TokenType.EQ,        6 },
            { TokenType.NEQ,       6 },

            { TokenType.AND,       5 },
            { TokenType.OR,        4 },

            { TokenType.NOT,       3 },
            { TokenType.BITNOT,    1 },
        };

    }
}
