namespace SUFFERING_Server_Software.Modding;

/// <summary>
/// Reads a mod's Lua source WITHOUT running it and reports any use of things mods may not touch.
/// This runs before the mod is loaded, so a mod that fails the scan never executes a single line.
///
/// This is the friendly front door, not the real wall: the sandbox in <see cref="ModSandbox"/>
/// already leaves these functions out, so even code that sneaks past the scan can't use them.
/// </summary>
internal static class ModScanner
{
    public readonly record struct Violation(int Line, string Name);

    // Names mods may not use at all. (Field and method names after '.' or ':' are fine.)
    private static readonly HashSet<string> Forbidden = new(StringComparer.Ordinal)
    {
        "io", "debug", "package", "require",
        "dofile", "loadfile", "load", "loadstring", "loadsafe", "loadfilesafe",
        "_G", "_ENV", "getfenv", "setfenv",
    };

    // The only parts of 'os' mods may use. Everything else (execute, exit, remove, getenv, ...) is blocked.
    private static readonly HashSet<string> AllowedOs = new(StringComparer.Ordinal)
    {
        "time", "clock", "date", "difftime",
    };

    private enum Kind { Ident, Dot, Colon, Other }

    private readonly record struct Token(Kind Kind, string Text, int Line);

    public static List<Violation> Scan(string source)
    {
        var tokens = Tokenize(source);
        var violations = new List<Violation>();

        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            if (t.Kind != Kind.Ident) continue;

            // After '.' or ':' this is a field or method name (player.id, obj:load()), not a global
            if (i > 0 && tokens[i - 1].Kind is Kind.Dot or Kind.Colon) continue;

            if (t.Text == "os")
            {
                if (i + 2 < tokens.Count && tokens[i + 1].Kind == Kind.Dot && tokens[i + 2].Kind == Kind.Ident)
                {
                    if (!AllowedOs.Contains(tokens[i + 2].Text))
                        violations.Add(new Violation(t.Line, "os." + tokens[i + 2].Text));
                }
                else
                {
                    // 'os' on its own, os["execute"], local o = os, ...
                    violations.Add(new Violation(t.Line, "os"));
                }
                continue;
            }

            if (Forbidden.Contains(t.Text))
                violations.Add(new Violation(t.Line, t.Text));
        }

        return violations;
    }

    // A small Lua tokenizer: it only needs to tell identifiers apart from strings and comments.
    private static List<Token> Tokenize(string s)
    {
        var tokens = new List<Token>();
        var i = 0;
        var line = 1;

        while (i < s.Length)
        {
            var c = s[i];

            if (c == '\n') { line++; i++; continue; }
            if (char.IsWhiteSpace(c)) { i++; continue; }

            // Comments: --[[ block ]] or -- to end of line
            if (c == '-' && i + 1 < s.Length && s[i + 1] == '-')
            {
                i += 2;
                if (!SkipLongBracket(s, ref i, ref line))
                    while (i < s.Length && s[i] != '\n') i++;
                continue;
            }

            // Long strings: [[ ... ]] or [==[ ... ]==]
            if (c == '[')
            {
                var startLine = line;
                if (SkipLongBracket(s, ref i, ref line))
                {
                    tokens.Add(new Token(Kind.Other, "str", startLine));
                    continue;
                }
            }

            // Quoted strings
            if (c is '"' or '\'')
            {
                var startLine = line;
                i++;
                while (i < s.Length && s[i] != c && s[i] != '\n')
                {
                    if (s[i] == '\\' && i + 1 < s.Length)
                    {
                        if (s[i + 1] == '\n') line++;
                        i += 2;
                    }
                    else i++;
                }
                if (i < s.Length && s[i] == c) i++;
                tokens.Add(new Token(Kind.Other, "str", startLine));
                continue;
            }

            // Numbers (so the '.' in 1.5 isn't mistaken for a field access)
            if (char.IsDigit(c) || (c == '.' && i + 1 < s.Length && char.IsDigit(s[i + 1])))
            {
                while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '.')) i++;
                tokens.Add(new Token(Kind.Other, "num", line));
                continue;
            }

            if (char.IsLetter(c) || c == '_')
            {
                var start = i;
                while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
                tokens.Add(new Token(Kind.Ident, s[start..i], line));
                continue;
            }

            if (c == '.')
            {
                if (i + 1 < s.Length && s[i + 1] == '.')
                {
                    // '..' (concat) or '...' (varargs)
                    i += i + 2 < s.Length && s[i + 2] == '.' ? 3 : 2;
                    tokens.Add(new Token(Kind.Other, "..", line));
                }
                else
                {
                    i++;
                    tokens.Add(new Token(Kind.Dot, ".", line));
                }
                continue;
            }

            if (c == ':')
            {
                if (i + 1 < s.Length && s[i + 1] == ':')
                {
                    i += 2;
                    tokens.Add(new Token(Kind.Other, "::", line));
                }
                else
                {
                    i++;
                    tokens.Add(new Token(Kind.Colon, ":", line));
                }
                continue;
            }

            i++;
            tokens.Add(new Token(Kind.Other, c.ToString(), line));
        }

        return tokens;
    }

    /// <summary>
    /// If a long bracket ([[ or [==[ ...) starts at <paramref name="i"/>, skips past its end and returns true.
    /// An unterminated one swallows the rest of the file.
    /// </summary>
    private static bool SkipLongBracket(string s, ref int i, ref int line)
    {
        if (i >= s.Length || s[i] != '[') return false;

        var p = i + 1;
        var level = 0;
        while (p < s.Length && s[p] == '=') { level++; p++; }
        if (p >= s.Length || s[p] != '[') return false;
        p++;

        var closer = "]" + new string('=', level) + "]";
        var end = s.IndexOf(closer, p, StringComparison.Ordinal);
        var stop = end < 0 ? s.Length : end + closer.Length;

        for (var k = p; k < stop; k++)
            if (s[k] == '\n') line++;

        i = stop;
        return true;
    }
}
