using System;
using System.Collections.Generic;

namespace FoundryChatBot.Utilities;

public enum CodeTokenKind
{
    Plain,
    Keyword,
    Type,
    String,
    Comment,
    Number
}

public sealed record CodeToken(CodeTokenKind Kind, string Text);

public static class CodeHighlighter
{
    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        // C# / JS / TS / Python / SQL / Bash common keywords
        "public", "private", "protected", "internal", "sealed", "static", "readonly", "const", "volatile",
        "class", "struct", "record", "interface", "enum", "namespace", "using", "import", "from", "export",
        "async", "await", "yield", "return", "throw", "try", "catch", "finally", "if", "else", "switch",
        "case", "default", "for", "foreach", "while", "do", "break", "continue", "in", "of", "new", "var",
        "let", "function", "def", "lambda", "with", "as", "is", "not", "and", "or", "true", "false", "null",
        "None", "True", "False", "SELECT", "FROM", "WHERE", "INSERT", "INTO", "VALUES", "UPDATE", "SET",
        "DELETE", "CREATE", "TABLE", "INDEX", "IF", "NOT", "EXISTS", "PRIMARY", "KEY", "FOREIGN", "REFERENCES",
        "ON", "ORDER", "BY", "ASC", "DESC", "DISTINCT", "LEFT", "JOIN", "LIKE", "ESCAPE", "PRAGMA", "AND", "OR"
    };

    private static readonly HashSet<string> BuiltinTypes = new(StringComparer.Ordinal)
    {
        "void", "bool", "byte", "int", "long", "float", "double", "decimal", "string", "object", "char",
        "Task", "ValueTask", "IAsyncEnumerable", "CancellationToken", "IEnumerable", "List", "Dictionary",
        "StringBuilder", "DateTime", "Guid", "TEXT", "INTEGER", "REAL", "BLOB"
    };

    public static IReadOnlyList<CodeToken> Tokenize(string code, string? language = null)
    {
        if (string.IsNullOrEmpty(code))
            return Array.Empty<CodeToken>();

        bool hashComments = string.Equals(language, "python", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(language, "py", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(language, "bash", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(language, "sh", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(language, "powershell", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(language, "ps1", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(language, "yaml", StringComparison.OrdinalIgnoreCase);

        bool sqlComments = string.Equals(language, "sql", StringComparison.OrdinalIgnoreCase);

        var tokens = new List<CodeToken>();
        int i = 0;
        int n = code.Length;

        while (i < n)
        {
            char c = code[i];

            // Line comments: //, #, or --
            if ((c == '/' && i + 1 < n && code[i + 1] == '/') ||
                (hashComments && c == '#') ||
                (sqlComments && c == '-' && i + 1 < n && code[i + 1] == '-'))
            {
                int start = i;
                while (i < n && code[i] != '\n')
                    i++;
                tokens.Add(new CodeToken(CodeTokenKind.Comment, code[start..i]));
                continue;
            }

            // Block comments: /* ... */
            if (c == '/' && i + 1 < n && code[i + 1] == '*')
            {
                int start = i;
                i += 2;
                while (i + 1 < n && !(code[i] == '*' && code[i + 1] == '/'))
                    i++;
                i = Math.Min(n, i + 2);
                tokens.Add(new CodeToken(CodeTokenKind.Comment, code[start..i]));
                continue;
            }

            // Quoted strings: "...", '...'
            if (c == '"' || c == '\'')
            {
                char quote = c;
                int start = i++;
                while (i < n)
                {
                    if (code[i] == '\\' && i + 1 < n)
                    {
                        i += 2;
                        continue;
                    }
                    if (code[i] == quote)
                    {
                        i++;
                        break;
                    }
                    if (code[i] == '\n')
                        break;
                    i++;
                }
                tokens.Add(new CodeToken(CodeTokenKind.String, code[start..i]));
                continue;
            }

            // Numbers
            if (char.IsDigit(c))
            {
                int start = i;
                while (i < n && (char.IsLetterOrDigit(code[i]) || code[i] == '.'))
                    i++;
                tokens.Add(new CodeToken(CodeTokenKind.Number, code[start..i]));
                continue;
            }

            // Identifiers / Keywords / Types
            if (char.IsLetter(c) || c == '_')
            {
                int start = i;
                while (i < n && (char.IsLetterOrDigit(code[i]) || code[i] == '_'))
                    i++;
                string word = code[start..i];
                CodeTokenKind kind = Keywords.Contains(word)
                    ? CodeTokenKind.Keyword
                    : BuiltinTypes.Contains(word)
                        ? CodeTokenKind.Type
                        : CodeTokenKind.Plain;
                tokens.Add(new CodeToken(kind, word));
                continue;
            }

            // Punctuation / whitespace batching
            int plainStart = i++;
            while (i < n &&
                   !char.IsLetterOrDigit(code[i]) &&
                   code[i] != '_' &&
                   code[i] != '"' &&
                   code[i] != '\'' &&
                   code[i] != '/' &&
                   !(hashComments && code[i] == '#') &&
                   !(sqlComments && code[i] == '-'))
            {
                i++;
            }
            tokens.Add(new CodeToken(CodeTokenKind.Plain, code[plainStart..i]));
        }

        return tokens;
    }
}
