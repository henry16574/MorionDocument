using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace Morion.Document.Equations;

public static partial class OmmlXmlCodec
{
    private const int DirectMaxDepth = 64;

    private static readonly string[] DirectAsciiStrings = BuildDirectAsciiStrings();
    private static readonly MathTokenKind[] DirectAsciiKinds = BuildDirectAsciiKinds();

    private static readonly FrozenDictionary<string, string> DirectBlackboardBold =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["R"] = "\u211D",
            ["N"] = "\u2115",
            ["Z"] = "\u2124",
            ["Q"] = "\u211A",
            ["C"] = "\u2102",
            ["P"] = "\u2119",
            ["E"] = "\uD835\uDD3C"
        }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, string>.AlternateLookup<ReadOnlySpan<char>> DirectBlackboardBoldSpan =
        DirectBlackboardBold.GetAlternateLookup<ReadOnlySpan<char>>();

    private static string[] BuildDirectAsciiStrings()
    {
        var arr = new string[128];
        for (int i = 0; i < arr.Length; i++)
        {
            arr[i] = ((char)i).ToString();
        }

        return arr;
    }

    private static MathTokenKind[] BuildDirectAsciiKinds()
    {
        var arr = new MathTokenKind[128];
        for (int i = 0; i < arr.Length; i++)
        {
            char c = (char)i;
            arr[i] = (c >= '0' && c <= '9')
                ? MathTokenKind.Number
                : ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z'))
                    ? MathTokenKind.Identifier
                    : MathTokenKind.Operator;
        }

        return arr;
    }

    /// <summary>
    /// Single-pass zero-AST LaTeX-to-OMML converter producing exact ECMA-376 <c>&lt;m:oMathPara&gt;</c>
    /// or <c>&lt;m:oMath&gt;</c> trees directly from <see cref="ReadOnlySpan{T}"/> without intermediate AST allocations.
    /// </summary>
    internal static XElement ParseLatexToOmmlDirect(
        string? latex,
        MathDisplayMode mode = MathDisplayMode.Display,
        MathEquationOptions? options = null)
    {
        MathEquationOptions opts = options ?? (mode == MathDisplayMode.Inline ? DefaultInlineOptions : DefaultDisplayOptions);
        bool includeWordRPr = options is not null;

        string halfPt = string.Empty;
        string? normColor = null;
        if (includeWordRPr)
        {
            double fontPt = double.IsFinite(opts.FontSizePt) && opts.FontSizePt > 0 ? opts.FontSizePt : 14.0;
            int halfPtInt = (int)System.Math.Round(fontPt * 2.0);
            halfPt = (uint)halfPtInt < (uint)CachedHalfPtStrings.Length
                ? CachedHalfPtStrings[halfPtInt]
                : halfPtInt.ToString(CultureInfo.InvariantCulture);
            if (!string.IsNullOrWhiteSpace(opts.ColorHex))
            {
                normColor = DocumentColor.NormalizeHex(opts.ColorHex);
            }
        }

        var ctx = new RunStyleContext(includeWordRPr, allowWordRunProperties: true, halfPt, normColor);
        var oMath = new XElement(M_oMath);
        if (mode == MathDisplayMode.Inline)
        {
            oMath.Add(new XAttribute(XmlnsM, M.NamespaceName));
        }

        if (!string.IsNullOrWhiteSpace(latex))
        {
            ReadOnlySpan<char> trimmed = StripOuterDelimitersDirect(latex.AsSpan());
            if (!trimmed.IsEmpty)
            {
                var state = new DirectParserState(trimmed, in ctx);
                state.ParseRowInto(oMath, DirectStopKind.None, depth: 0);
            }
        }

        if (mode == MathDisplayMode.Inline)
        {
            return oMath;
        }

        string jcVal = opts.Alignment switch
        {
            TextAlignment.Left => "left",
            TextAlignment.Right => "right",
            _ => "center"
        };

        var oMathPara = new XElement(M_oMathPara, new XAttribute(XmlnsM, M.NamespaceName));
        oMathPara.Add(new XElement(M_oMathParaPr, new XElement(M_jc, new XAttribute(M_val, jcVal))));
        oMathPara.Add(oMath);
        return oMathPara;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ReadOnlySpan<char> StripOuterDelimitersDirect(ReadOnlySpan<char> span)
    {
        span = span.Trim();
        if (span.Length < 2 || (span[0] != '$' && span[0] != '\\'))
        {
            return span;
        }

        if (span.Length >= 4 && span[0] == '$' && span[1] == '$' && span[^2] == '$' && span[^1] == '$')
        {
            ReadOnlySpan<char> inner = span[2..^2];
            if (inner.IndexOf("$$", StringComparison.Ordinal) < 0) return inner.Trim();
        }

        if (span[0] == '$' && span[^1] == '$' && span[1] != '$')
        {
            ReadOnlySpan<char> inner = span[1..^1];
            if (inner.IndexOf('$') < 0) return inner.Trim();
        }

        if (span.Length >= 4 && span[0] == '\\' && span[^2] == '\\')
        {
            if (span[1] == '[' && span[^1] == ']')
            {
                ReadOnlySpan<char> inner = span[2..^2];
                if (inner.IndexOf(@"\]", StringComparison.Ordinal) < 0) return inner.Trim();
            }

            if (span[1] == '(' && span[^1] == ')')
            {
                ReadOnlySpan<char> inner = span[2..^2];
                if (inner.IndexOf(@"\)", StringComparison.Ordinal) < 0) return inner.Trim();
            }
        }

        return span;
    }

    private enum DirectStopKind : byte
    {
        None = 0,
        CloseBrace = 1,
        CloseBracket = 2,
        RightCmd = 3,
        EnvCell = 4
    }

    private enum DirectAtomKind : byte
    {
        None = 0,
        Single = 1,
        Multi = 2,
        Nary = 3
    }

    private readonly struct DirectAtom
    {
        public readonly DirectAtomKind Kind;
        public readonly XElement? Element;
        public readonly string? NarySymbol;
        public readonly bool LimitsAboveBelow;

        private DirectAtom(DirectAtomKind kind, XElement? element, string? narySymbol, bool limitsAboveBelow)
        {
            Kind = kind;
            Element = element;
            NarySymbol = narySymbol;
            LimitsAboveBelow = limitsAboveBelow;
        }

        public static DirectAtom None => default;
        public static DirectAtom EmptyMulti => new(DirectAtomKind.Multi, null, null, false);
        public static DirectAtom Single(XElement el) => new(DirectAtomKind.Single, el, null, false);
        public static DirectAtom Multi(XElement containerEl) => new(DirectAtomKind.Multi, containerEl, null, false);
        public static DirectAtom Nary(string symbol, bool limitsAboveBelow) => new(DirectAtomKind.Nary, null, symbol, limitsAboveBelow);
    }

    private ref partial struct DirectParserState
    {
        private readonly ReadOnlySpan<char> _src;
        private readonly RunStyleContext _ctx;
        private int _pos;
        private bool _bold;
        private bool _italic;

        public DirectParserState(ReadOnlySpan<char> src, in RunStyleContext ctx)
        {
            _src = src;
            _ctx = ctx;
            _pos = 0;
            _bold = false;
            _italic = false;
        }

        public void ParseRowInto(XElement container, DirectStopKind stop, int depth)
        {
            if (depth >= DirectMaxDepth - 1)
            {
                return;
            }

            bool canFastEmit = !_bold && !_italic && !_ctx.IncludeWordRunProperties;

            while (_pos < _src.Length)
            {
                SkipWhitespace();
                if (_pos >= _src.Length) break;

                char ch = _src[_pos];
                if (ch == '}')
                {
                    if (stop == DirectStopKind.CloseBrace) break;
                    _pos++;
                    continue;
                }

                if (stop != DirectStopKind.None && IsStopHit(stop, ch))
                {
                    break;
                }

                // Inline ASCII single-char / digit-run fast path bypassing DirectAtom wrapper & BuildMathRun.
                if (canFastEmit && ch > ' ' && ch < 0x7F && ch is not ('{' or '\\' or '_' or '^' or '\''))
                {
                    string text;
                    if ((uint)(ch - '0') <= 9)
                    {
                        text = ReadNumberText(ch);
                    }
                    else
                    {
                        _pos++;
                        text = DirectAsciiStrings[ch];
                    }

                    SkipWhitespace();
                    if (_pos >= _src.Length || _src[_pos] is not ('_' or '^' or '\''))
                    {
                        container.Add(new XElement(M_r, new XElement(M_t, text)));
                        continue;
                    }

                    DirectAtom scripted = AttachScripts(DirectAtom.Single(new XElement(M_r, new XElement(M_t, text))), depth + 1);
                    AppendAtomToContainer(container, scripted);
                    continue;
                }

                int posBefore = _pos;
                DirectAtom atom = ParsePrimaryAndScripts(depth + 1);
                if (atom.Kind != DirectAtomKind.None)
                {
                    AppendAtomToContainer(container, atom);
                }
                else if (_pos == posBefore)
                {
                    break;
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private readonly bool IsStopHit(DirectStopKind stop, char ch) => stop switch
        {
            DirectStopKind.CloseBracket => ch == ']',
            DirectStopKind.RightCmd => ch == '\\' && PeekStopToken(@"\right"),
            DirectStopKind.EnvCell => ch == '&' || (ch == '\\' && (PeekMatches(@"\\") || PeekStopToken(@"\end"))),
            _ => false
        };

        private string ReadNumberText(char firstDigit)
        {
            int start = _pos;
            bool seenDot = false;
            while (_pos < _src.Length)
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
            return len == 1 ? DirectAsciiStrings[firstDigit] : _src.Slice(start, len).ToString();
        }

        private DirectAtom ParseBraceGroupAsAtom(int depth)
        {
            if (depth >= DirectMaxDepth - 1)
            {
                return DirectAtom.EmptyMulti;
            }

            DirectAtom first = DirectAtom.None;
            XElement? multi = null;
            int count = 0;

            while (_pos < _src.Length)
            {
                SkipWhitespace();
                if (_pos >= _src.Length || _src[_pos] == '}')
                {
                    break;
                }

                int posBefore = _pos;
                DirectAtom next = ParsePrimaryAndScripts(depth + 1);
                if (next.Kind != DirectAtomKind.None)
                {
                    if (count == 0)
                    {
                        first = next;
                    }
                    else
                    {
                        if (count == 1)
                        {
                            multi = new XElement(M_e);
                            AppendAtomToContainer(multi, first);
                        }

                        AppendAtomToContainer(multi!, next);
                    }

                    count++;
                }
                else if (_pos == posBefore)
                {
                    break;
                }
            }

            if (count == 0) return DirectAtom.EmptyMulti;
            if (count == 1) return first;
            return DirectAtom.Multi(multi!);
        }

        private DirectAtom ParsePrimaryAndScripts(int depth)
        {
            DirectAtom core = ParseAtom(depth);
            if (core.Kind == DirectAtomKind.None)
            {
                return DirectAtom.None;
            }

            return AttachScripts(core, depth);
        }

        private DirectAtom AttachScripts(DirectAtom core, int depth)
        {
            XElement? subEl = null;
            XElement? supEl = null;

            while (_pos < _src.Length)
            {
                SkipWhitespace();
                if (_pos >= _src.Length) break;

                char ch = _src[_pos];
                if (ch == '_' && subEl is null)
                {
                    _pos++;
                    subEl = new XElement(M_sub);
                    ParseScriptArgumentInto(subEl, depth + 1);
                    continue;
                }

                if (ch == '^' && supEl is null)
                {
                    _pos++;
                    supEl = new XElement(M_sup);
                    ParseScriptArgumentInto(supEl, depth + 1);
                    continue;
                }

                if (ch == '\'' && core.Kind != DirectAtomKind.Nary)
                {
                    int primeCount = 0;
                    while (_pos < _src.Length && _src[_pos] == '\'')
                    {
                        primeCount++;
                        _pos++;
                    }

                    string primeText = primeCount switch
                    {
                        1 => "\u2032",
                        2 => "\u2032\u2032",
                        _ => new string('\u2032', primeCount)
                    };
                    supEl ??= new XElement(M_sup);
                    supEl.Add(BuildMathRun(primeText, MathTokenKind.Operator, in _ctx, _bold, _italic));
                    continue;
                }

                break;
            }

            if (core.Kind == DirectAtomKind.Nary)
            {
                return DirectAtom.Single(BuildNaryElement(core.NarySymbol!, core.LimitsAboveBelow, subEl, supEl));
            }

            if (subEl is null && supEl is null)
            {
                return core;
            }

            XElement baseEl = ToArgElement(M_e, core);
            if (subEl is not null && supEl is not null)
            {
                var el = new XElement(M_sSubSup, new XElement(M_sSubSupPr));
                el.Add(baseEl);
                el.Add(subEl);
                el.Add(supEl);
                return DirectAtom.Single(el);
            }

            if (subEl is not null)
            {
                var el = new XElement(M_sSub, new XElement(M_sSubPr));
                el.Add(baseEl);
                el.Add(subEl);
                return DirectAtom.Single(el);
            }

            var supWrapper = new XElement(M_sSup, new XElement(M_sSupPr));
            supWrapper.Add(baseEl);
            supWrapper.Add(supEl!);
            return DirectAtom.Single(supWrapper);
        }

        private XElement BuildNaryElement(string symbol, bool limitsAboveBelow, XElement? subEl, XElement? supEl)
        {
            string safeSymbol = SanitizeOmmlAttrChar(symbol);
            if (!IsSingleUnicodeScalar(safeSymbol))
            {
                XElement current = BuildMathRun(safeSymbol, MathTokenKind.FunctionName, in _ctx, _bold, _italic);
                if (subEl is not null)
                {
                    subEl.Name = M_lim;
                    var limLow = new XElement(M_limLow, new XElement(M_limLowPr));
                    limLow.Add(new XElement(M_e, current));
                    limLow.Add(subEl);
                    current = limLow;
                }

                if (supEl is not null)
                {
                    supEl.Name = M_lim;
                    var limUpp = new XElement(M_limUpp, new XElement(M_limUppPr));
                    limUpp.Add(new XElement(M_e, current));
                    limUpp.Add(supEl);
                    current = limUpp;
                }

                return current;
            }

            var naryPr = new XElement(M_naryPr, new XElement(M_chr, new XAttribute(M_val, safeSymbol)));
            naryPr.Add(new XElement(M_limLoc, new XAttribute(M_val, limitsAboveBelow ? "undOvr" : "subSup")));
            if (subEl is null) naryPr.Add(new XElement(M_subHide, new XAttribute(M_val, "1")));
            if (supEl is null) naryPr.Add(new XElement(M_supHide, new XAttribute(M_val, "1")));

            var naryEl = new XElement(M_nary, naryPr);
            naryEl.Add(subEl ?? new XElement(M_sub));
            naryEl.Add(supEl ?? new XElement(M_sup));
            naryEl.Add(new XElement(M_e));
            return naryEl;
        }

        private void ParseScriptArgumentInto(XElement target, int depth)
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

        private DirectAtom ParseAtom(int depth)
        {
            if (depth >= DirectMaxDepth || _pos >= _src.Length)
            {
                return DirectAtom.None;
            }

            SkipWhitespace();
            if (_pos >= _src.Length)
            {
                return DirectAtom.None;
            }

            char ch = _src[_pos];

            if (ch == '{')
            {
                _pos++;
                DirectAtom group = ParseBraceGroupAsAtom(depth + 1);
                if (_pos < _src.Length && _src[_pos] == '}') _pos++;
                return group;
            }

            if (ch == '\\')
            {
                return ParseCommand(depth);
            }

            if (ch == '\u25AF')
            {
                _pos++;
                return DirectAtom.Single(BuildMathRun("\u25AF", MathTokenKind.Operator, in _ctx));
            }

            if ((uint)(ch - '0') <= 9)
            {
                return DirectAtom.Single(BuildMathRun(ReadNumberText(ch), MathTokenKind.Number, in _ctx, _bold, _italic));
            }

            if (ch == '_' || ch == '^')
            {
                return DirectAtom.Single(BuildMathRun(string.Empty, MathTokenKind.Identifier, in _ctx, _bold, _italic));
            }

            if (ch < 128)
            {
                _pos++;
                return DirectAtom.Single(BuildMathRun(DirectAsciiStrings[ch], DirectAsciiKinds[ch], in _ctx, _bold, _italic));
            }

            if (char.IsHighSurrogate(ch) && _pos + 1 < _src.Length && char.IsLowSurrogate(_src[_pos + 1]))
            {
                string astral = _src.Slice(_pos, 2).ToString();
                _pos += 2;
                int cp = char.ConvertToUtf32(astral[0], astral[1]);
                bool isLetter = CharUnicodeInfo.GetUnicodeCategory(cp) is
                    UnicodeCategory.UppercaseLetter or
                    UnicodeCategory.LowercaseLetter or
                    UnicodeCategory.TitlecaseLetter or
                    UnicodeCategory.ModifierLetter or
                    UnicodeCategory.OtherLetter;
                return DirectAtom.Single(BuildMathRun(astral, isLetter ? MathTokenKind.Identifier : MathTokenKind.Operator, in _ctx, _bold, _italic));
            }

            if (char.IsSurrogate(ch))
            {
                _pos++;
                return DirectAtom.None;
            }

            _pos++;
            MathTokenKind kind = char.IsLetter(ch) ? MathTokenKind.Identifier : MathTokenKind.Operator;
            return DirectAtom.Single(BuildMathRun(ch.ToString(), kind, in _ctx, _bold, _italic));
        }
    }
}
