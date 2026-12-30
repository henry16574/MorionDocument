using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace Morion.Document.Equations;

public static partial class OmmlXmlCodec
{
    private enum DirectCmdKind : byte
    {
        Token = 0,
        NarySubSup = 1,
        NaryUndOvr = 2,
        Placeholder = 3,
        FracBar = 4,
        FracSkewed = 5,
        Binom = 6,
        Sqrt = 7,
        Left = 8,
        Right = 9,
        Begin = 10,
        Text = 11,
        Bold = 12,
        BoldItalic = 13,
        Italic = 14,
        BlackboardBold = 15,
        Accent = 16,
        BarTop = 17,
        BarBot = 18,
        Overbrace = 19,
        Underbrace = 20,
        SpaceToken = 21
    }

    private readonly struct DirectCmdEntry(DirectCmdKind kind, string? text, MathTokenKind tokenKind = MathTokenKind.Operator)
    {
        public readonly DirectCmdKind Kind = kind;
        public readonly string? Text = text;
        public readonly MathTokenKind TokenKind = tokenKind;
    }

    private static readonly FrozenDictionary<string, DirectCmdEntry> DirectCommands = BuildDirectCommands();
    private static readonly FrozenDictionary<string, DirectCmdEntry>.AlternateLookup<ReadOnlySpan<char>> DirectCommandsSpan =
        DirectCommands.GetAlternateLookup<ReadOnlySpan<char>>();

    private static FrozenDictionary<string, DirectCmdEntry> BuildDirectCommands()
    {
        var map = new Dictionary<string, DirectCmdEntry>(MathLatexCatalog.PrebuiltCommandTokens.Count + 48, StringComparer.Ordinal);

        // Lowest precedence: symbols & named functions.
        foreach (KeyValuePair<string, MathTokenNode> kvp in MathLatexCatalog.PrebuiltCommandTokens)
        {
            map[kvp.Key] = new DirectCmdEntry(DirectCmdKind.Token, kvp.Value.Text, kvp.Value.Kind);
        }

        // Middle precedence: N-ary operators.
        foreach (KeyValuePair<string, string> kvp in MathLatexCatalog.NaryOperators)
        {
            DirectCmdKind k = kvp.Key.EndsWith("int", StringComparison.Ordinal)
                ? DirectCmdKind.NarySubSup
                : DirectCmdKind.NaryUndOvr;
            map[kvp.Key] = new DirectCmdEntry(k, kvp.Value);
        }

        // Highest precedence: structural LaTeX commands.
        map["placeholder"] = new DirectCmdEntry(DirectCmdKind.Placeholder, "\u25AF");
        map["quad"] = new DirectCmdEntry(DirectCmdKind.SpaceToken, "\u2001");
        map["qquad"] = new DirectCmdEntry(DirectCmdKind.SpaceToken, "\u2001\u2001");
        map["frac"] = new DirectCmdEntry(DirectCmdKind.FracBar, "bar");
        map["dfrac"] = new DirectCmdEntry(DirectCmdKind.FracBar, "bar");
        map["tfrac"] = new DirectCmdEntry(DirectCmdKind.FracSkewed, "skw");
        map["binom"] = new DirectCmdEntry(DirectCmdKind.Binom, null);
        map["sqrt"] = new DirectCmdEntry(DirectCmdKind.Sqrt, null);
        map["left"] = new DirectCmdEntry(DirectCmdKind.Left, null);
        map["right"] = new DirectCmdEntry(DirectCmdKind.Right, null);
        map["begin"] = new DirectCmdEntry(DirectCmdKind.Begin, null);
        map["text"] = new DirectCmdEntry(DirectCmdKind.Text, null);
        map["mathrm"] = new DirectCmdEntry(DirectCmdKind.Text, null);
        map["mbox"] = new DirectCmdEntry(DirectCmdKind.Text, null);
        map["mathbf"] = new DirectCmdEntry(DirectCmdKind.Bold, null);
        map["boldsymbol"] = new DirectCmdEntry(DirectCmdKind.BoldItalic, null);
        map["mathit"] = new DirectCmdEntry(DirectCmdKind.Italic, null);
        map["mathbb"] = new DirectCmdEntry(DirectCmdKind.BlackboardBold, null);
        map["hat"] = new DirectCmdEntry(DirectCmdKind.Accent, "\u0302");
        map["bar"] = new DirectCmdEntry(DirectCmdKind.Accent, "\u0304");
        map["vec"] = new DirectCmdEntry(DirectCmdKind.Accent, "\u20D7");
        map["dot"] = new DirectCmdEntry(DirectCmdKind.Accent, "\u0307");
        map["ddot"] = new DirectCmdEntry(DirectCmdKind.Accent, "\u0308");
        map["tilde"] = new DirectCmdEntry(DirectCmdKind.Accent, "\u0303");
        map["widetilde"] = new DirectCmdEntry(DirectCmdKind.Accent, "\u0303");
        map["overline"] = new DirectCmdEntry(DirectCmdKind.BarTop, null);
        map["underline"] = new DirectCmdEntry(DirectCmdKind.BarBot, null);
        map["overbrace"] = new DirectCmdEntry(DirectCmdKind.Overbrace, null);
        map["underbrace"] = new DirectCmdEntry(DirectCmdKind.Underbrace, null);

        return map.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private ref partial struct DirectParserState
    {
        private DirectAtom ParseCommand(int depth)
        {
            _pos++;
            if (_pos >= _src.Length)
            {
                return DirectAtom.Single(BuildMathRun("\\", MathTokenKind.Operator, in _ctx, _bold, _italic));
            }

            char first = _src[_pos];
            if (!IsAsciiOrUnicodeLetter(first))
            {
                if (char.IsHighSurrogate(first) && _pos + 1 < _src.Length && char.IsLowSurrogate(_src[_pos + 1]))
                {
                    string astralEsc = _src.Slice(_pos, 2).ToString();
                    _pos += 2;
                    return DirectAtom.Single(BuildMathRun(astralEsc, MathTokenKind.Operator, in _ctx, _bold, _italic));
                }

                _pos++;
                return first switch
                {
                    ',' or ' ' => DirectAtom.Single(BuildMathRun("\u2009", MathTokenKind.Operator, in _ctx)),
                    ':' => DirectAtom.Single(BuildMathRun("\u2005", MathTokenKind.Operator, in _ctx)),
                    ';' => DirectAtom.Single(BuildMathRun("\u2004", MathTokenKind.Operator, in _ctx)),
                    '!' => DirectAtom.None,
                    '|' => DirectAtom.Single(BuildMathRun("\u2016", MathTokenKind.Operator, in _ctx, _bold, _italic)),
                    _ => DirectAtom.Single(BuildMathRun(first < 128 ? DirectAsciiStrings[first] : first.ToString(), MathTokenKind.Operator, in _ctx, _bold, _italic))
                };
            }

            int start = _pos;
            while (_pos < _src.Length && IsAsciiOrUnicodeLetter(_src[_pos]))
            {
                _pos++;
            }

            ReadOnlySpan<char> cmd = _src.Slice(start, _pos - start);
            if (!DirectCommandsSpan.TryGetValue(cmd, out DirectCmdEntry entry))
            {
                return DirectAtom.Single(BuildMathRun(cmd.ToString(), MathTokenKind.Identifier, in _ctx, _bold, _italic));
            }

            switch (entry.Kind)
            {
                case DirectCmdKind.Token:
                    return DirectAtom.Single(BuildMathRun(entry.Text!, entry.TokenKind, in _ctx, _bold, _italic));

                case DirectCmdKind.SpaceToken:
                    return DirectAtom.Single(BuildMathRun(entry.Text!, MathTokenKind.Operator, in _ctx));

                case DirectCmdKind.NarySubSup:
                    return DirectAtom.Nary(entry.Text!, limitsAboveBelow: false);

                case DirectCmdKind.NaryUndOvr:
                    return DirectAtom.Nary(entry.Text!, limitsAboveBelow: true);

                case DirectCmdKind.Placeholder:
                    SkipWhitespace();
                    if (_pos < _src.Length && _src[_pos] == '{')
                    {
                        _ = ReadRawBraceSpan();
                    }

                    return DirectAtom.Single(BuildMathRun("\u25AF", MathTokenKind.Operator, in _ctx));

                case DirectCmdKind.FracBar:
                case DirectCmdKind.FracSkewed:
                {
                    var fEl = new XElement(M_f, new XElement(M_fPr, new XElement(M_type, new XAttribute(M_val, entry.Text!))));
                    var numEl = new XElement(M_num);
                    ParseBraceOrAtomInto(numEl, depth + 1);
                    var denEl = new XElement(M_den);
                    ParseBraceOrAtomInto(denEl, depth + 1);
                    fEl.Add(numEl);
                    fEl.Add(denEl);
                    return DirectAtom.Single(fEl);
                }

                case DirectCmdKind.Binom:
                {
                    var fEl = new XElement(M_f, new XElement(M_fPr, new XElement(M_type, new XAttribute(M_val, "noBar"))));
                    var topEl = new XElement(M_num);
                    ParseBraceOrAtomInto(topEl, depth + 1);
                    var botEl = new XElement(M_den);
                    ParseBraceOrAtomInto(botEl, depth + 1);
                    fEl.Add(topEl);
                    fEl.Add(botEl);

                    var dPr = new XElement(M_dPr, new XElement(M_begChr, new XAttribute(M_val, "(")));
                    dPr.Add(new XElement(M_endChr, new XAttribute(M_val, ")")));
                    var dEl = new XElement(M_d, dPr);
                    dEl.Add(new XElement(M_e, fEl));
                    return DirectAtom.Single(dEl);
                }

                case DirectCmdKind.Sqrt:
                {
                    SkipWhitespace();
                    var radPr = new XElement(M_radPr);
                    var degEl = new XElement(M_deg);
                    if (_pos < _src.Length && _src[_pos] == '[')
                    {
                        _pos++;
                        ParseRowInto(degEl, DirectStopKind.CloseBracket, depth + 2);
                        if (_pos < _src.Length && _src[_pos] == ']') _pos++;
                    }
                    else
                    {
                        radPr.Add(new XElement(M_degHide, new XAttribute(M_val, "1")));
                    }

                    var radBody = new XElement(M_e);
                    ParseBraceOrAtomInto(radBody, depth + 1);
                    var radEl = new XElement(M_rad, radPr);
                    radEl.Add(degEl);
                    radEl.Add(radBody);
                    return DirectAtom.Single(radEl);
                }

                case DirectCmdKind.Left:
                {
                    string open = ReadDelimiterSymbol();
                    var innerEl = new XElement(M_e);
                    ParseRowInto(innerEl, DirectStopKind.RightCmd, depth + 2);
                    string close = ")";
                    if (PeekStopToken(@"\right"))
                    {
                        _pos += @"\right".Length;
                        close = ReadDelimiterSymbol();
                    }

                    string safeOpen = open == "." ? string.Empty : SanitizeOmmlSingleChar(open);
                    string safeClose = close == "." ? string.Empty : SanitizeOmmlSingleChar(close);
                    var dPr = new XElement(M_dPr, new XElement(M_begChr, new XAttribute(M_val, safeOpen)));
                    dPr.Add(new XElement(M_endChr, new XAttribute(M_val, safeClose)));
                    var dEl = new XElement(M_d, dPr);
                    dEl.Add(innerEl);
                    return DirectAtom.Single(dEl);
                }

                case DirectCmdKind.Right:
                    _ = ReadDelimiterSymbol();
                    return DirectAtom.None;

                case DirectCmdKind.Begin:
                    return DirectAtom.Single(ParseEnvironmentElement(depth + 1));

                case DirectCmdKind.Text:
                {
                    ReadOnlySpan<char> raw = ReadRawBraceSpan();
                    string txt = raw.IsEmpty ? string.Empty : raw.ToString();
                    return DirectAtom.Single(BuildMathRun(txt, MathTokenKind.Text, in _ctx, _bold, _italic));
                }

                case DirectCmdKind.Bold:
                case DirectCmdKind.BoldItalic:
                {
                    bool prevBold = _bold;
                    bool prevItalic = _italic;
                    _bold = true;
                    if (entry.Kind == DirectCmdKind.BoldItalic) _italic = true;
                    DirectAtom styled = ParseBraceOrAtomAsAtom(depth + 1);
                    _bold = prevBold;
                    _italic = prevItalic;
                    return styled;
                }

                case DirectCmdKind.Italic:
                {
                    bool prevItalic = _italic;
                    _italic = true;
                    DirectAtom styled = ParseBraceOrAtomAsAtom(depth + 1);
                    _italic = prevItalic;
                    return styled;
                }

                case DirectCmdKind.BlackboardBold:
                {
                    ReadOnlySpan<char> arg = ReadRawBraceSpan();
                    string bb = DirectBlackboardBoldSpan.TryGetValue(arg, out string? mapped)
                        ? mapped
                        : (arg.Length == 1 && arg[0] < 128 ? DirectAsciiStrings[arg[0]] : arg.ToString());
                    return DirectAtom.Single(BuildMathRun(bb, MathTokenKind.Identifier, in _ctx, _bold, _italic));
                }

                case DirectCmdKind.Accent:
                    return BuildAccentAtom(depth + 1, entry.Text!);

                case DirectCmdKind.BarTop:
                    return BuildBarAtom(depth + 1, "top");

                case DirectCmdKind.BarBot:
                    return BuildBarAtom(depth + 1, "bot");

                case DirectCmdKind.Overbrace:
                    return BuildGroupChrAtom(depth + 1, isOver: true);

                case DirectCmdKind.Underbrace:
                    return BuildGroupChrAtom(depth + 1, isOver: false);

                default:
                    return DirectAtom.Single(BuildMathRun(cmd.ToString(), MathTokenKind.Identifier, in _ctx, _bold, _italic));
            }
        }

        private DirectAtom BuildAccentAtom(int depth, string accChar)
        {
            var accEl = new XElement(M_acc, new XElement(M_accPr, new XElement(M_chr, new XAttribute(M_val, accChar))));
            var baseEl = new XElement(M_e);
            ParseBraceOrAtomInto(baseEl, depth);
            accEl.Add(baseEl);
            return DirectAtom.Single(accEl);
        }

        private DirectAtom BuildBarAtom(int depth, string pos)
        {
            var barEl = new XElement(M_bar, new XElement(M_barPr, new XElement(M_pos, new XAttribute(M_val, pos))));
            var baseEl = new XElement(M_e);
            ParseBraceOrAtomInto(baseEl, depth);
            barEl.Add(baseEl);
            return DirectAtom.Single(barEl);
        }

        private DirectAtom BuildGroupChrAtom(int depth, bool isOver)
        {
            var gPr = new XElement(M_groupChrPr, new XElement(M_chr, new XAttribute(M_val, isOver ? "\u23DE" : "\u23DF")));
            gPr.Add(new XElement(M_pos, new XAttribute(M_val, isOver ? "top" : "bot")));
            gPr.Add(new XElement(M_vertJc, new XAttribute(M_val, isOver ? "bot" : "top")));
            var gEl = new XElement(M_groupChr, gPr);
            var baseEl = new XElement(M_e);
            ParseBraceOrAtomInto(baseEl, depth);
            gEl.Add(baseEl);
            return DirectAtom.Single(gEl);
        }

        private XElement ParseEnvironmentElement(int depth)
        {
            bool savedBold = _bold;
            bool savedItalic = _italic;
            _bold = false;
            _italic = false;

            ReadOnlySpan<char> env = ReadRawBraceSpan().Trim();
            var mEl = new XElement(M_m, new XElement(M_mPr));
            var currentMr = new XElement(M_mr);
            bool pendingCellAfterAmpersand = false;

            while (_pos < _src.Length && depth + 1 < DirectMaxDepth)
            {
                SkipWhitespace();
                if (_pos >= _src.Length) break;
                if (PeekStopToken(@"\end"))
                {
                    if (pendingCellAfterAmpersand)
                    {
                        currentMr.Add(new XElement(M_e));
                        pendingCellAfterAmpersand = false;
                    }

                    _pos += @"\end".Length;
                    _ = ReadRawBraceSpan();
                    break;
                }

                int posBefore = _pos;
                var cellEl = new XElement(M_e);
                ParseRowInto(cellEl, DirectStopKind.EnvCell, depth + 1);
                currentMr.Add(cellEl);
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
                    mEl.Add(currentMr);
                    currentMr = new XElement(M_mr);
                    continue;
                }
            }

            if (pendingCellAfterAmpersand)
            {
                currentMr.Add(new XElement(M_e));
            }

            if (currentMr.HasElements)
            {
                mEl.Add(currentMr);
            }

            if (mEl.FirstNode == mEl.LastNode)
            {
                mEl.Add(new XElement(M_mr, new XElement(M_e)));
            }

            _bold = savedBold;
            _italic = savedItalic;

            (string? openCh, string? closeCh) = env switch
            {
                "pmatrix" => ("(", ")"),
                "bmatrix" => ("[", "]"),
                "Bmatrix" => ("{", "}"),
                "vmatrix" => ("|", "|"),
                "Vmatrix" => ("\u2016", "\u2016"),
                "cases" => ("{", string.Empty),
                _ => (null, null)
            };

            if (openCh is not null)
            {
                var outerDPr = new XElement(M_dPr, new XElement(M_begChr, new XAttribute(M_val, openCh)));
                outerDPr.Add(new XElement(M_endChr, new XAttribute(M_val, closeCh ?? string.Empty)));
                var outerD = new XElement(M_d, outerDPr);
                outerD.Add(new XElement(M_e, mEl));
                return outerD;
            }

            return mEl;
        }

        private void ParseBraceOrAtomInto(XElement target, int depth)
        {
            SkipWhitespace();
            if (_pos >= _src.Length)
            {
                target.Add(BuildMathRun(string.Empty, MathTokenKind.Identifier, in _ctx, _bold, _italic));
                return;
            }

            if (_src[_pos] == '{')
            {
                _pos++;
                ParseRowInto(target, DirectStopKind.CloseBrace, depth + 1);
                if (_pos < _src.Length && _src[_pos] == '}') _pos++;
                return;
            }

            DirectAtom atom = ParseAtom(depth);
            if (atom.Kind == DirectAtomKind.None)
            {
                target.Add(BuildMathRun(string.Empty, MathTokenKind.Identifier, in _ctx, _bold, _italic));
            }
            else
            {
                AppendAtomToContainer(target, atom);
            }
        }

        private DirectAtom ParseBraceOrAtomAsAtom(int depth)
        {
            SkipWhitespace();
            if (_pos >= _src.Length)
            {
                return DirectAtom.Single(BuildMathRun(string.Empty, MathTokenKind.Identifier, in _ctx, _bold, _italic));
            }

            if (_src[_pos] == '{')
            {
                _pos++;
                DirectAtom group = ParseBraceGroupAsAtom(depth + 1);
                if (_pos < _src.Length && _src[_pos] == '}') _pos++;
                return group;
            }

            DirectAtom atom = ParseAtom(depth);
            return atom.Kind == DirectAtomKind.None
                ? DirectAtom.Single(BuildMathRun(string.Empty, MathTokenKind.Identifier, in _ctx, _bold, _italic))
                : atom;
        }

        private string ReadDelimiterSymbol()
        {
            SkipWhitespace();
            if (_pos >= _src.Length) return string.Empty;
            if (_src[_pos] == '\\')
            {
                _pos++;
                if (_pos >= _src.Length) return string.Empty;
                if (IsAsciiOrUnicodeLetter(_src[_pos]))
                {
                    int start = _pos;
                    while (_pos < _src.Length && IsAsciiOrUnicodeLetter(_src[_pos]))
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

                char esc = _src[_pos];
                if (char.IsHighSurrogate(esc) && _pos + 1 < _src.Length && char.IsLowSurrogate(_src[_pos + 1]))
                {
                    string astralEsc = _src.Slice(_pos, 2).ToString();
                    _pos += 2;
                    return astralEsc;
                }

                _pos++;
                return esc switch
                {
                    '{' => "{",
                    '}' => "}",
                    '|' => "\u2016",
                    _ => esc < 128 ? DirectAsciiStrings[esc] : esc.ToString()
                };
            }

            char c = _src[_pos];
            if (c < 128)
            {
                _pos++;
                return DirectAsciiStrings[c];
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

        private ReadOnlySpan<char> ReadRawBraceSpan()
        {
            SkipWhitespace();
            if (_pos >= _src.Length || _src[_pos] != '{')
            {
                return ReadOnlySpan<char>.Empty;
            }

            _pos++;
            int start = _pos;
            int braceDepth = 1;
            while (_pos < _src.Length && braceDepth > 0)
            {
                char c = _src[_pos++];
                if (c == '{')
                {
                    braceDepth++;
                }
                else if (c == '}')
                {
                    braceDepth--;
                    if (braceDepth == 0)
                    {
                        return _src.Slice(start, _pos - 1 - start);
                    }
                }
            }

            return _src[start.._pos];
        }

        private static void AppendAtomToContainer(XElement container, DirectAtom atom)
        {
            switch (atom.Kind)
            {
                case DirectAtomKind.Single:
                    container.Add(atom.Element!);
                    break;
                case DirectAtomKind.Multi:
                    if (atom.Element is { HasElements: true } multi)
                    {
                        XNode? cur = multi.FirstNode;
                        while (cur is not null)
                        {
                            XNode? next = cur.NextNode;
                            cur.Remove();
                            container.Add(cur);
                            cur = next;
                        }
                    }
                    break;
                case DirectAtomKind.Nary:
                    // Unreachable via ParsePrimaryAndScripts; kept for safety.
                    break;
            }
        }

        private static XElement ToArgElement(XName name, DirectAtom atom)
        {
            if (atom.Kind == DirectAtomKind.Multi)
            {
                if (atom.Element is null)
                {
                    return new XElement(name);
                }

                atom.Element.Name = name;
                return atom.Element;
            }

            var el = new XElement(name);
            if (atom.Kind == DirectAtomKind.Single)
            {
                el.Add(atom.Element!);
            }

            return el;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void SkipWhitespace()
        {
            while (_pos < _src.Length && _src[_pos] == ' ')
            {
                _pos++;
            }

            if (_pos < _src.Length)
            {
                char c = _src[_pos];
                if (c < ' ' || c >= 0x0085)
                {
                    SkipWhitespaceSlow();
                }
            }
        }

        private void SkipWhitespaceSlow()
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

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private readonly bool PeekChar(char expected) =>
            _pos < _src.Length && _src[_pos] == expected;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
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

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool IsAsciiOrUnicodeLetter(char c) =>
            c < 128
                ? ((uint)((c | 0x20) - 'a') <= ('z' - 'a'))
                : char.IsLetter(c);
    }
}
