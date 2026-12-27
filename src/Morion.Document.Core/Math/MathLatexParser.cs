using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Text;

namespace Morion.Document.Equations;

/// <summary>
/// Pure `.NET 10` AOT-safe recursive-descent LaTeX parser converting LaTeX equations
/// into structured <see cref="MathNode"/> syntax trees with cycle/depth protection (<c>MaxDepth = 64</c>).
/// Never throws on partial or malformed interactive user input.
/// </summary>
public static class MathLatexParser
{
    private const int MaxDepth = 64;

    private static readonly FrozenDictionary<string, MathTokenNode> BlackboardBoldTokens =
        new Dictionary<string, MathTokenNode>(StringComparer.Ordinal)
        {
            ["R"] = new("\u211D", MathTokenKind.Identifier),
            ["N"] = new("\u2115", MathTokenKind.Identifier),
            ["Z"] = new("\u2124", MathTokenKind.Identifier),
            ["Q"] = new("\u211A", MathTokenKind.Identifier),
            ["C"] = new("\u2102", MathTokenKind.Identifier),
            ["P"] = new("\u2119", MathTokenKind.Identifier),
            ["E"] = new("\uD835\uDD3C", MathTokenKind.Identifier)
        }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, MathTokenNode>.AlternateLookup<ReadOnlySpan<char>> BlackboardBoldSpan =
        BlackboardBoldTokens.GetAlternateLookup<ReadOnlySpan<char>>();

    private static readonly FrozenDictionary<string, MathNaryNode> PrebuiltBareNaryNodes = BuildPrebuiltBareNaryNodes();

    private static readonly FrozenDictionary<string, MathNaryNode>.AlternateLookup<ReadOnlySpan<char>> PrebuiltBareNaryNodesSpan =
        PrebuiltBareNaryNodes.GetAlternateLookup<ReadOnlySpan<char>>();

    private static FrozenDictionary<string, MathNaryNode> BuildPrebuiltBareNaryNodes()
    {
        var dict = new Dictionary<string, MathNaryNode>(MathLatexCatalog.NaryOperators.Count, StringComparer.Ordinal);
        foreach (KeyValuePair<string, string> kvp in MathLatexCatalog.NaryOperators)
        {
            dict[kvp.Key] = new MathNaryNode(
                kvp.Value,
                LowerLimit: null,
                UpperLimit: null,
                Body: null,
                LimitsAboveBelow: !kvp.Key.EndsWith("int", StringComparison.Ordinal));
        }

        return dict.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static readonly MathTokenNode[] AsciiTokens = BuildAsciiTokens();
    private static readonly MathTokenNode EmptyIdentifierToken = new(string.Empty, MathTokenKind.Identifier);
    private static readonly MathTokenNode SinglePrimeToken = new("\u2032", MathTokenKind.Operator);
    private static readonly MathTokenNode DoublePrimeToken = new("\u2032\u2032", MathTokenKind.Operator);
    private static readonly MathTokenNode DoublePipeToken = new("\u2016", MathTokenKind.Operator);

    private static readonly MathSpaceNode SpaceThin = new(MathSpaceKind.Thin);
    private static readonly MathSpaceNode SpaceMedium = new(MathSpaceKind.Medium);
    private static readonly MathSpaceNode SpaceThick = new(MathSpaceKind.Thick);
    private static readonly MathSpaceNode SpaceQuad = new(MathSpaceKind.Quad);
    private static readonly MathSpaceNode SpaceDoubleQuad = new(MathSpaceKind.DoubleQuad);

    private static MathTokenNode[] BuildAsciiTokens()
    {
        var table = new MathTokenNode[128];
        for (int i = 0; i < 128; i++)
        {
            char c = (char)i;
            MathTokenKind kind = (c >= '0' && c <= '9')
                ? MathTokenKind.Number
                : ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z'))
                    ? MathTokenKind.Identifier
                    : MathTokenKind.Operator;
            table[i] = new MathTokenNode(c.ToString(), kind);
        }

        return table;
    }

    /// <summary>Parses a LaTeX math string into a <see cref="MathRowNode"/> AST. Never throws on malformed input.</summary>
    public static MathRowNode Parse(string? latex)
    {
        if (string.IsNullOrWhiteSpace(latex))
        {
            return MathRowNode.Empty;
        }

        ReadOnlySpan<char> trimmed = StripOuterMathDelimiters(latex.AsSpan());
        if (trimmed.IsEmpty)
        {
            return MathRowNode.Empty;
        }

        var parser = new ParserState(trimmed);
        return parser.ParseRow(stopToken: null, depth: 0);
    }

    /// <summary>Attempts to parse a non-empty LaTeX string into a <see cref="MathRowNode"/>.</summary>
    public static bool TryParse(string? latex, out MathRowNode root)
    {
        if (string.IsNullOrWhiteSpace(latex))
        {
            root = MathRowNode.Empty;
            return false;
        }

        root = Parse(latex);
        return root.Children.Count > 0;
    }

    private static ReadOnlySpan<char> StripOuterMathDelimiters(ReadOnlySpan<char> span)
    {
        span = span.Trim();
        if (span.Length < 2)
        {
            return span;
        }

        char first = span[0];
        if (first != '$' && first != '\\')
        {
            return span;
        }

        if (first == '$')
        {
            if (span.Length >= 4 && span[1] == '$' && span[^2] == '$' && span[^1] == '$')
            {
                ReadOnlySpan<char> inner = span[2..^2];
                if (inner.IndexOf("$$", StringComparison.Ordinal) < 0)
                {
                    return inner.Trim();
                }
            }

            if (span[^1] == '$' && span[1] != '$')
            {
                ReadOnlySpan<char> inner = span[1..^1];
                if (inner.IndexOf('$') < 0)
                {
                    return inner.Trim();
                }
            }

            return span;
        }

        if (span.Length >= 4 && span[^2] == '\\')
        {
            if (span[1] == '[' && span[^1] == ']')
            {
                ReadOnlySpan<char> inner = span[2..^2];
                if (inner.IndexOf(@"\]", StringComparison.Ordinal) < 0)
                {
                    return inner.Trim();
                }
            }

            if (span[1] == '(' && span[^1] == ')')
            {
                ReadOnlySpan<char> inner = span[2..^2];
                if (inner.IndexOf(@"\)", StringComparison.Ordinal) < 0)
                {
                    return inner.Trim();
                }
            }
        }

        return span;
    }

    private ref struct ParserState
    {
        private readonly ReadOnlySpan<char> _src;
        private int _pos;

        public ParserState(ReadOnlySpan<char> src)
        {
            _src = src;
            _pos = 0;
        }

        public MathRowNode ParseRow(string? stopToken, int depth) =>
            (MathRowNode)ParseRowCore(stopToken, depth, unwrapSingle: false);

        private MathNode ParseRowCore(string? stopToken, int depth, bool unwrapSingle)
        {
            if (depth >= MaxDepth || depth + 1 >= MaxDepth)
            {
                return MathRowNode.Empty;
            }

            MathNode? n0 = null, n1 = null, n2 = null, n3 = null, n4 = null, n5 = null, n6 = null, n7 = null;
            List<MathNode>? overflow = null;
            int count = 0;

            while (!IsAtEnd())
            {
                SkipWhitespace();
                if (IsAtEnd()) break;

                if (stopToken is not null && PeekStopToken(stopToken))
                {
                    break;
                }

                if (_src[_pos] == '}')
                {
                    if (stopToken == "}")
                    {
                        break;
                    }

                    // Stray closing brace in partial user input — consume safely.
                    _pos++;
                    continue;
                }

                if (stopToken is "\\\\" or "&" or "\\end" &&
                    (PeekMatches(@"\\") || PeekChar('&') || PeekStopToken(@"\end")))
                {
                    break;
                }

                int posBefore = _pos;
                MathNode? atom = ParsePrimaryAndScripts(depth + 1);
                if (atom is not null)
                {
                    switch (count)
                    {
                        case 0: n0 = atom; break;
                        case 1: n1 = atom; break;
                        case 2: n2 = atom; break;
                        case 3: n3 = atom; break;
                        case 4: n4 = atom; break;
                        case 5: n5 = atom; break;
                        case 6: n6 = atom; break;
                        case 7: n7 = atom; break;
                        case 8:
                            overflow = new List<MathNode>(16) { n0!, n1!, n2!, n3!, n4!, n5!, n6!, n7!, atom };
                            break;
                        default:
                            overflow!.Add(atom);
                            break;
                    }

                    count++;
                }
                else if (_pos == posBefore)
                {
                    // Depth limit or unparseable token prevented progress — terminate cleanly instead of hanging.
                    break;
                }
            }

            if (count == 0)
            {
                return MathRowNode.Empty;
            }

            if (count == 1 && unwrapSingle)
            {
                return n0!;
            }

            if (overflow is not null)
            {
                return new MathRowNode(overflow);
            }

            MathNode[] exact = count switch
            {
                1 => [n0!],
                2 => [n0!, n1!],
                3 => [n0!, n1!, n2!],
                4 => [n0!, n1!, n2!, n3!],
                5 => [n0!, n1!, n2!, n3!, n4!],
                6 => [n0!, n1!, n2!, n3!, n4!, n5!],
                7 => [n0!, n1!, n2!, n3!, n4!, n5!, n6!],
                _ => [n0!, n1!, n2!, n3!, n4!, n5!, n6!, n7!]
            };
            return new MathRowNode(exact);
        }

        private MathNode? ParsePrimaryAndScripts(int depth)
        {
            MathNode? core = ParseAtom(depth);
            if (core is null)
            {
                return null;
            }

            MathNode? sub = null;
            MathNode? sup = null;
            while (!IsAtEnd())
            {
                SkipWhitespace();
                if (IsAtEnd()) break;

                char ch = _src[_pos];
                if (ch == '_' && sub is null)
                {
                    _pos++;
                    sub = ParseScriptArgument(depth + 1);
                    continue;
                }

                if (ch == '^' && sup is null)
                {
                    _pos++;
                    sup = ParseScriptArgument(depth + 1);
                    continue;
                }

                if (ch == '\'' && core is not MathNaryNode)
                {
                    int primeCount = 0;
                    while (!IsAtEnd() && _src[_pos] == '\'')
                    {
                        primeCount++;
                        _pos++;
                    }

                    MathTokenNode primeNode = primeCount switch
                    {
                        1 => SinglePrimeToken,
                        2 => DoublePrimeToken,
                        _ => new MathTokenNode(new string('\u2032', primeCount), MathTokenKind.Operator)
                    };
                    sup = sup is null ? primeNode : new MathRowNode([sup, primeNode]);
                    continue;
                }

                break;
            }

            if (sub is null && sup is null)
            {
                return core;
            }

            if (core is MathNaryNode nary)
            {
                return nary with
                {
                    LowerLimit = sub ?? nary.LowerLimit,
                    UpperLimit = sup ?? nary.UpperLimit
                };
            }

            return new MathScriptNode(core, sub, sup);
        }

        private MathNode ParseScriptArgument(int depth)
        {
            SkipWhitespace();
            if (IsAtEnd())
            {
                return EmptyIdentifierToken;
            }

            if (_src[_pos] == '{')
            {
                return ParseBraceGroup(depth);
            }

            MathNode? atom = ParseAtom(depth);
            return atom ?? EmptyIdentifierToken;
        }

        private MathNode? ParseAtom(int depth)
        {
            if (depth >= MaxDepth || IsAtEnd())
            {
                return null;
            }

            SkipWhitespace();
            if (IsAtEnd())
            {
                return null;
            }

            char ch = _src[_pos];

            if (ch == '{')
            {
                return ParseBraceGroup(depth);
            }

            if (ch == '\\')
            {
                return ParseCommand(depth);
            }

            if (ch == '\u25AF')
            {
                _pos++;
                return MathPlaceholderNode.Instance;
            }

            if ((uint)(ch - '0') <= 9)
            {
                int start = _pos;
                bool seenDot = false;
                while (!IsAtEnd())
                {
                    char d = _src[_pos];
                    if ((uint)(d - '0') <= 9)
                    {
                        _pos++;
                    }
                    else if (d == '.' && !seenDot && _pos + 1 < _src.Length && (uint)(_src[_pos + 1] - '0') <= 9)
                    {
                        seenDot = true;
                        _pos++;
                    }
                    else
                    {
                        break;
                    }
                }

                int len = _pos - start;
                if (len == 1)
                {
                    return AsciiTokens[ch];
                }

                return new MathTokenNode(_src.Slice(start, len).ToString(), MathTokenKind.Number);
            }

            if (ch == '_' || ch == '^')
            {
                // Orphan sub/superscript in incomplete LaTeX input: synthesize empty base.
                return EmptyIdentifierToken;
            }

            if (ch < 128)
            {
                _pos++;
                return AsciiTokens[ch];
            }

            if (char.IsHighSurrogate(ch) && _pos + 1 < _src.Length && char.IsLowSurrogate(_src[_pos + 1]))
            {
                string astral = _src.Slice(_pos, 2).ToString();
                _pos += 2;
                return new MathTokenNode(astral, IsUnicodeLetterText(astral) ? MathTokenKind.Identifier : MathTokenKind.Operator);
            }

            if (char.IsSurrogate(ch))
            {
                _pos++;
                return null;
            }

            _pos++;
            MathTokenKind kind = char.IsLetter(ch) ? MathTokenKind.Identifier : MathTokenKind.Operator;
            return new MathTokenNode(ch.ToString(), kind);
        }

        private MathNode ParseBraceGroup(int depth)
        {
            if (IsAtEnd() || _src[_pos] != '{')
            {
                return ParseScriptArgument(depth);
            }

            _pos++; // '{'
            MathNode result = ParseRowCore("}", depth + 1, unwrapSingle: true);
            if (!IsAtEnd() && _src[_pos] == '}')
            {
                _pos++;
            }

            return result;
        }

        private MathNode? ParseCommand(int depth)
        {
            _pos++; // '\'
            if (IsAtEnd())
            {
                return AsciiTokens['\\'];
            }

            char first = _src[_pos];
            if (!IsAsciiOrUnicodeLetter(first))
            {
                _pos++;
                return first switch
                {
                    ',' => SpaceThin,
                    ':' => SpaceMedium,
                    ';' => SpaceThick,
                    '!' => null,
                    '{' => AsciiTokens['{'],
                    '}' => AsciiTokens['}'],
                    '|' => DoublePipeToken,
                    ' ' => SpaceThin,
                    _ => first < 128 ? AsciiTokens[first] : new MathTokenNode(first.ToString(), MathTokenKind.Operator)
                };
            }

            int start = _pos;
            while (!IsAtEnd() && IsAsciiOrUnicodeLetter(_src[_pos]))
            {
                _pos++;
            }

            ReadOnlySpan<char> cmd = _src.Slice(start, _pos - start);

            switch (cmd)
            {
                case "placeholder":
                {
                    SkipWhitespace();
                    if (!IsAtEnd() && _src[_pos] == '{')
                    {
                        _ = ParseBraceGroup(depth);
                    }

                    return MathPlaceholderNode.Instance;
                }
                case "quad": return SpaceQuad;
                case "qquad": return SpaceDoubleQuad;
                case "frac" or "dfrac" or "tfrac":
                {
                    MathNode num = ParseBraceOrAtom(depth + 1);
                    MathNode den = ParseBraceOrAtom(depth + 1);
                    MathFractionKind kind = cmd is "tfrac" ? MathFractionKind.Skewed : MathFractionKind.Bar;
                    return new MathFractionNode(num, den, kind);
                }
                case "binom":
                {
                    MathNode top = ParseBraceOrAtom(depth + 1);
                    MathNode bot = ParseBraceOrAtom(depth + 1);
                    return new MathDelimiterNode("(", ")", [new MathFractionNode(top, bot, MathFractionKind.NoBar)]);
                }
                case "sqrt":
                {
                    SkipWhitespace();
                    MathNode? deg = null;
                    if (!IsAtEnd() && _src[_pos] == '[')
                    {
                        _pos++;
                        deg = ParseRowCore("]", depth + 1, unwrapSingle: true);
                        if (!IsAtEnd() && _src[_pos] == ']') _pos++;
                    }

                    MathNode rad = ParseBraceOrAtom(depth + 1);
                    return new MathRadicalNode(rad, deg);
                }
                case "left":
                    return ParseDelimitedGroup(depth + 1);
                case "right":
                    // Orphan \right — return null safely
                    _ = ReadDelimiterSymbol();
                    return null;
                case "begin":
                    return ParseEnvironment(depth + 1);
                case "text" or "mathrm" or "mbox":
                    return new MathTokenNode(ReadRawBraceText(), MathTokenKind.Text);
                case "mathbf" or "boldsymbol":
                    return ApplyTokenStyle(ParseBraceOrAtom(depth + 1), bold: true, italic: cmd is "boldsymbol");
                case "mathit":
                    return ApplyTokenStyle(ParseBraceOrAtom(depth + 1), bold: false, italic: true);
                case "mathbb":
                {
                    ReadOnlySpan<char> arg = ReadRawBraceSpan();
                    if (BlackboardBoldSpan.TryGetValue(arg, out MathTokenNode? mapped))
                    {
                        return mapped;
                    }

                    if (arg.Length == 1 && arg[0] < 128)
                    {
                        return AsciiTokens[arg[0]];
                    }

                    return new MathTokenNode(arg.ToString(), MathTokenKind.Identifier);
                }
                case "hat": return new MathAccentNode(ParseBraceOrAtom(depth + 1), MathAccentKind.Hat);
                case "bar": return new MathAccentNode(ParseBraceOrAtom(depth + 1), MathAccentKind.Bar);
                case "vec": return new MathAccentNode(ParseBraceOrAtom(depth + 1), MathAccentKind.Vec);
                case "dot": return new MathAccentNode(ParseBraceOrAtom(depth + 1), MathAccentKind.Dot);
                case "ddot": return new MathAccentNode(ParseBraceOrAtom(depth + 1), MathAccentKind.DoubleDot);
                case "tilde" or "widetilde": return new MathAccentNode(ParseBraceOrAtom(depth + 1), MathAccentKind.Tilde);
                case "overline": return new MathAccentNode(ParseBraceOrAtom(depth + 1), MathAccentKind.Overline);
                case "underline": return new MathAccentNode(ParseBraceOrAtom(depth + 1), MathAccentKind.Underline);
                case "overbrace": return new MathAccentNode(ParseBraceOrAtom(depth + 1), MathAccentKind.Overbrace);
                case "underbrace": return new MathAccentNode(ParseBraceOrAtom(depth + 1), MathAccentKind.Underbrace);
            }

            if (PrebuiltBareNaryNodesSpan.TryGetValue(cmd, out MathNaryNode? prebuiltNary))
            {
                return prebuiltNary;
            }

            if (MathLatexCatalog.PrebuiltCommandTokensSpan.TryGetValue(cmd, out MathTokenNode? prebuiltToken))
            {
                return prebuiltToken;
            }

            return new MathTokenNode(cmd.ToString(), MathTokenKind.Identifier);
        }

        private MathDelimiterNode ParseDelimitedGroup(int depth)
        {
            string open = ReadDelimiterSymbol();
            MathRowNode inner = ParseRow(@"\right", depth + 1);
            string close = ")";
            if (PeekStopToken(@"\right"))
            {
                _pos += @"\right".Length;
                close = ReadDelimiterSymbol();
            }

            return new MathDelimiterNode(open == "." ? string.Empty : open, close == "." ? string.Empty : close, [inner]);
        }

        private string ReadDelimiterSymbol()
        {
            SkipWhitespace();
            if (IsAtEnd()) return string.Empty;
            if (_src[_pos] == '\\')
            {
                _pos++;
                if (IsAtEnd()) return string.Empty;
                if (char.IsLetter(_src[_pos]))
                {
                    int start = _pos;
                    while (!IsAtEnd() && char.IsLetter(_src[_pos]))
                    {
                        _pos++;
                    }

                    ReadOnlySpan<char> cmd = _src.Slice(start, _pos - start);
                    return cmd switch
                    {
                        "langle" => "\u27E8",
                        "rangle" => "\u27E9",
                        "lfloor" => "\u230A",
                        "rfloor" => "\u230B",
                        "lceil" => "\u2308",
                        "rceil" => "\u2309",
                        "lbrace" => "{",
                        "rbrace" => "}",
                        "lbrack" => "[",
                        "rbrack" => "]",
                        "vert" => "|",
                        "Vert" => "\u2016",
                        _ => MathLatexCatalog.CommandToUnicodeSpan.TryGetValue(cmd, out string? mapped) ? mapped : cmd.ToString()
                    };
                }

                char esc = _src[_pos++];
                return esc switch
                {
                    '{' => "{",
                    '}' => "}",
                    '|' => "\u2016",
                    _ => esc < 128 ? AsciiTokens[esc].Text : esc.ToString()
                };
            }

            char c = _src[_pos];
            if (c < 128)
            {
                _pos++;
                return AsciiTokens[c].Text;
            }

            if (char.IsHighSurrogate(c) && _pos + 1 < _src.Length && char.IsLowSurrogate(_src[_pos + 1]))
            {
                string astralDelim = _src.Slice(_pos, 2).ToString();
                _pos += 2;
                return astralDelim;
            }

            _pos++;
            return c.ToString();
        }

        private MathMatrixNode ParseEnvironment(int depth)
        {
            ReadOnlySpan<char> env = ReadRawBraceSpan().Trim();
            var rows = new List<IReadOnlyList<MathNode>>(4);
            var currentRow = new List<MathNode>(4);
            bool pendingCellAfterAmpersand = false;

            while (!IsAtEnd() && depth + 1 < MaxDepth)
            {
                SkipWhitespace();
                if (IsAtEnd()) break;
                if (PeekStopToken(@"\end"))
                {
                    if (pendingCellAfterAmpersand)
                    {
                        currentRow.Add(MathRowNode.Empty);
                        pendingCellAfterAmpersand = false;
                    }

                    _pos += @"\end".Length;
                    _ = ReadRawBraceSpan();
                    break;
                }

                int posBefore = _pos;
                MathNode cell = ParseRowCore(@"\end", depth + 1, unwrapSingle: true);
                currentRow.Add(cell);
                pendingCellAfterAmpersand = false;

                SkipWhitespace();
                if (_pos == posBefore && !PeekChar('&') && !PeekMatches(@"\\") && !PeekStopToken(@"\end"))
                {
                    break;
                }

                if (PeekChar('&'))
                {
                    _pos++;
                    pendingCellAfterAmpersand = true;
                    continue;
                }

                if (PeekMatches(@"\\"))
                {
                    _pos += 2;
                    rows.Add(currentRow);
                    currentRow = new List<MathNode>(4);
                    continue;
                }
            }

            if (pendingCellAfterAmpersand)
            {
                currentRow.Add(MathRowNode.Empty);
            }

            if (currentRow.Count > 0)
            {
                rows.Add(currentRow);
            }

            MathMatrixKind kind = env switch
            {
                "pmatrix" => MathMatrixKind.Parenthesized,
                "bmatrix" => MathMatrixKind.Bracketed,
                "Bmatrix" => MathMatrixKind.Braced,
                "vmatrix" => MathMatrixKind.Barred,
                "Vmatrix" => MathMatrixKind.DoubleBarred,
                "cases" => MathMatrixKind.Cases,
                "aligned" or "align" or "align*" => MathMatrixKind.Aligned,
                _ => MathMatrixKind.Plain
            };

            return new MathMatrixNode(rows, kind);
        }

        private MathNode ParseBraceOrAtom(int depth)
        {
            SkipWhitespace();
            if (IsAtEnd())
            {
                return EmptyIdentifierToken;
            }

            return _src[_pos] == '{' ? ParseBraceGroup(depth) : (ParseAtom(depth) ?? EmptyIdentifierToken);
        }

        private ReadOnlySpan<char> ReadRawBraceSpan()
        {
            SkipWhitespace();
            if (IsAtEnd() || _src[_pos] != '{')
            {
                return ReadOnlySpan<char>.Empty;
            }

            _pos++;
            int start = _pos;
            int depth = 1;
            while (!IsAtEnd() && depth > 0)
            {
                char c = _src[_pos++];
                if (c == '{')
                {
                    depth++;
                }
                else if (c == '}')
                {
                    depth--;
                    if (depth == 0)
                    {
                        return _src.Slice(start, _pos - 1 - start);
                    }
                }
            }

            return _src[start.._pos];
        }

        private string ReadRawBraceText()
        {
            ReadOnlySpan<char> span = ReadRawBraceSpan();
            return span.IsEmpty ? string.Empty : span.ToString();
        }

        private static MathNode ApplyTokenStyle(MathNode node, bool bold, bool italic)
        {
            switch (node)
            {
                case MathTokenNode tok:
                    return tok with { IsBold = tok.IsBold || bold, IsItalic = tok.IsItalic || italic };
                case MathRowNode row:
                {
                    var styled = new MathNode[row.Children.Count];
                    for (int i = 0; i < row.Children.Count; i++)
                    {
                        styled[i] = ApplyTokenStyle(row.Children[i], bold, italic);
                    }

                    return new MathRowNode(styled);
                }
                case MathScriptNode s:
                    return new MathScriptNode(
                        ApplyTokenStyle(s.Base, bold, italic),
                        s.Subscript is not null ? ApplyTokenStyle(s.Subscript, bold, italic) : null,
                        s.Superscript is not null ? ApplyTokenStyle(s.Superscript, bold, italic) : null);
                case MathAccentNode a:
                    return new MathAccentNode(ApplyTokenStyle(a.Base, bold, italic), a.Kind);
                case MathFractionNode f:
                    return new MathFractionNode(
                        ApplyTokenStyle(f.Numerator, bold, italic),
                        ApplyTokenStyle(f.Denominator, bold, italic),
                        f.Kind);
                case MathRadicalNode r:
                    return new MathRadicalNode(
                        ApplyTokenStyle(r.Radicand, bold, italic),
                        r.Degree is not null ? ApplyTokenStyle(r.Degree, bold, italic) : null);
                case MathDelimiterNode d:
                {
                    var styledItems = new MathNode[d.Items.Count];
                    for (int i = 0; i < d.Items.Count; i++)
                    {
                        styledItems[i] = ApplyTokenStyle(d.Items[i], bold, italic);
                    }

                    return new MathDelimiterNode(d.OpenSymbol, d.CloseSymbol, styledItems, d.Separator);
                }
                default:
                    return node;
            }
        }

        private void SkipWhitespace()
        {
            while (_pos < _src.Length)
            {
                char c = _src[_pos];
                if (c <= ' ' ? (c is ' ' or '\t' or '\r' or '\n' or '\v' or '\f') : (c >= 0x0085 && char.IsWhiteSpace(c)))
                {
                    _pos++;
                }
                else
                {
                    break;
                }
            }
        }

        private readonly bool IsAtEnd() => _pos >= _src.Length;

        private readonly bool PeekChar(char expected) =>
            _pos < _src.Length && _src[_pos] == expected;

        private readonly bool PeekMatches(string token) =>
            _pos + token.Length <= _src.Length &&
            _src.Slice(_pos, token.Length).SequenceEqual(token.AsSpan());

        private readonly bool PeekStopToken(string token)
        {
            if (!PeekMatches(token))
            {
                return false;
            }

            if (token.Length >= 2 && token[0] == '\\' && IsAsciiOrUnicodeLetter(token[^1]))
            {
                int after = _pos + token.Length;
                if (after < _src.Length && IsAsciiOrUnicodeLetter(_src[after]))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsAsciiOrUnicodeLetter(char c) =>
            c < 128
                ? ((uint)((c | 0x20) - 'a') <= ('z' - 'a'))
                : char.IsLetter(c);

        private static bool IsUnicodeLetterText(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            if (char.IsLetter(text[0]))
            {
                return true;
            }

            if (text.Length >= 2 && char.IsHighSurrogate(text[0]) && char.IsLowSurrogate(text[1]))
            {
                int cp = char.ConvertToUtf32(text[0], text[1]);
                return System.Globalization.CharUnicodeInfo.GetUnicodeCategory(cp) is
                    System.Globalization.UnicodeCategory.UppercaseLetter or
                    System.Globalization.UnicodeCategory.LowercaseLetter or
                    System.Globalization.UnicodeCategory.TitlecaseLetter or
                    System.Globalization.UnicodeCategory.ModifierLetter or
                    System.Globalization.UnicodeCategory.OtherLetter;
            }

            return false;
        }
    }
}
