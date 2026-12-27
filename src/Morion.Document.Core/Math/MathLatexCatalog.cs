using System;
using System.Collections.Frozen;
using System.Collections.Generic;

namespace Morion.Document.Equations;

/// <summary>
/// Built-in NativeAOT catalog of LaTeX symbol mappings, 12 classic equation presets,
/// 9 structural template categories, and 4 symbol palette categories.
/// </summary>
public static class MathLatexCatalog
{
    /// <summary>Maps LaTeX command names (without leading backslash) to Unicode glyphs.</summary>
    public static FrozenDictionary<string, string> CommandToUnicode { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // Lowercase Greek
            ["alpha"] = "\u03B1", ["beta"] = "\u03B2", ["gamma"] = "\u03B3", ["delta"] = "\u03B4",
            ["epsilon"] = "\u03B5", ["varepsilon"] = "\u03B5", ["zeta"] = "\u03B6", ["eta"] = "\u03B7",
            ["theta"] = "\u03B8", ["vartheta"] = "\u03D1", ["iota"] = "\u03B9", ["kappa"] = "\u03BA",
            ["lambda"] = "\u03BB", ["mu"] = "\u03BC", ["nu"] = "\u03BD", ["xi"] = "\u03BE",
            ["pi"] = "\u03C0", ["varpi"] = "\u03D6", ["rho"] = "\u03C1", ["sigma"] = "\u03C3",
            ["varsigma"] = "\u03C2", ["tau"] = "\u03C4", ["upsilon"] = "\u03C5", ["phi"] = "\u03C6",
            ["varphi"] = "\u03D5", ["chi"] = "\u03C7", ["psi"] = "\u03C8", ["omega"] = "\u03C9",

            // Uppercase Greek
            ["Gamma"] = "\u0393", ["Delta"] = "\u0394", ["Theta"] = "\u0398", ["Lambda"] = "\u039B",
            ["Xi"] = "\u039E", ["Pi"] = "\u03A0", ["Sigma"] = "\u03A3", ["Upsilon"] = "\u03A5",
            ["Phi"] = "\u03A6", ["Psi"] = "\u03A8", ["Omega"] = "\u03A9",

            // Binary operators & arithmetic
            ["pm"] = "\u00B1", ["mp"] = "\u2213", ["times"] = "\u00D7", ["div"] = "\u00F7",
            ["cdot"] = "\u00B7", ["ast"] = "\u2217", ["star"] = "\u22C6", ["circ"] = "\u2218",
            ["bullet"] = "\u2022", ["oplus"] = "\u2295", ["otimes"] = "\u2297", ["setminus"] = "\u2216",

            // Relations
            ["neq"] = "\u2260", ["ne"] = "\u2260", ["leq"] = "\u2264", ["le"] = "\u2264",
            ["geq"] = "\u2265", ["ge"] = "\u2265", ["approx"] = "\u2248", ["equiv"] = "\u2261",
            ["cong"] = "\u2245", ["sim"] = "\u223C", ["simeq"] = "\u2243", ["propto"] = "\u221D",
            ["ll"] = "\u226A", ["gg"] = "\u226B", ["prec"] = "\u227A", ["succ"] = "\u227B",

            // Calculus, sets, logic & geometry
            ["infty"] = "\u221E", ["partial"] = "\u2202", ["nabla"] = "\u2207", ["dots"] = "\u2026",
            ["cdots"] = "\u22EF", ["vdots"] = "\u22EE", ["ddots"] = "\u22F1", ["ldots"] = "\u2026",
            ["in"] = "\u2208", ["notin"] = "\u2209", ["ni"] = "\u220B", ["subset"] = "\u2282",
            ["subseteq"] = "\u2286", ["supset"] = "\u2283", ["supseteq"] = "\u2287",
            ["cup"] = "\u222A", ["cap"] = "\u2229", ["emptyset"] = "\u2205", ["varnothing"] = "\u2205",
            ["forall"] = "\u2200", ["exists"] = "\u2203", ["neg"] = "\u00AC", ["lnot"] = "\u00AC",
            ["land"] = "\u2227", ["lor"] = "\u2228", ["therefore"] = "\u2234", ["because"] = "\u2235",
            ["angle"] = "\u2220", ["perp"] = "\u22A5", ["parallel"] = "\u2225", ["deg"] = "\u00B0",
            ["prime"] = "\u2032", ["hbar"] = "\u210F", ["ell"] = "\u2113", ["Re"] = "\u211C", ["Im"] = "\u2111",

            // Arrows
            ["to"] = "\u2192", ["rightarrow"] = "\u2192", ["leftarrow"] = "\u2190",
            ["leftrightarrow"] = "\u2194", ["Rightarrow"] = "\u21D2", ["Leftarrow"] = "\u21D0",
            ["Leftrightarrow"] = "\u21D4", ["iff"] = "\u21D4", ["implies"] = "\u21D2",
            ["mapsto"] = "\u21A6", ["uparrow"] = "\u2191", ["downarrow"] = "\u2193",

            // Named multi-character symbols when standalone
            ["sum"] = "\u2211", ["prod"] = "\u220F", ["coprod"] = "\u2210",
            ["int"] = "\u222B", ["iint"] = "\u222C", ["iiint"] = "\u222D", ["oint"] = "\u222E",
            ["bigcup"] = "\u22C3", ["bigcap"] = "\u22C2", ["bigvee"] = "\u22C1", ["bigwedge"] = "\u22C0"
        }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>Reverse mapping from Unicode symbols back to canonical LaTeX commands.</summary>
    public static FrozenDictionary<string, string> UnicodeToCommand { get; } = BuildReverseSymbolMap();

    /// <summary>Standard mathematical function names rendered upright (<c>sin, cos, lim, ...</c>).</summary>
    public static FrozenSet<string> NamedFunctions { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "sin", "cos", "tan", "cot", "sec", "csc", "arcsin", "arccos", "arctan",
        "sinh", "cosh", "tanh", "log", "ln", "lg", "exp", "lim", "limsup", "liminf",
        "sup", "inf", "max", "min", "arg", "det", "dim", "gcd", "hom", "ker", "Pr", "mod"
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Large n-ary operators supporting lower/upper limits (<c>\sum, \prod, \int, ...</c>).</summary>
    public static FrozenDictionary<string, string> NaryOperators { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["sum"] = "\u2211",
            ["prod"] = "\u220F",
            ["coprod"] = "\u2210",
            ["int"] = "\u222B",
            ["iint"] = "\u222C",
            ["iiint"] = "\u222D",
            ["oint"] = "\u222E",
            ["bigcup"] = "\u22C3",
            ["bigcap"] = "\u22C2",
            ["bigvee"] = "\u22C1",
            ["bigwedge"] = "\u22C0",
            ["lim"] = "lim"
        }.ToFrozenDictionary(StringComparer.Ordinal);

    internal static readonly FrozenDictionary<string, string>.AlternateLookup<ReadOnlySpan<char>> CommandToUnicodeSpan =
        CommandToUnicode.GetAlternateLookup<ReadOnlySpan<char>>();

    internal static readonly FrozenDictionary<string, string>.AlternateLookup<ReadOnlySpan<char>> NaryOperatorsSpan =
        NaryOperators.GetAlternateLookup<ReadOnlySpan<char>>();

    internal static readonly FrozenDictionary<string, MathTokenNode> PrebuiltCommandTokens = BuildPrebuiltCommandTokens();

    internal static readonly FrozenDictionary<string, MathTokenNode>.AlternateLookup<ReadOnlySpan<char>> PrebuiltCommandTokensSpan =
        PrebuiltCommandTokens.GetAlternateLookup<ReadOnlySpan<char>>();

    private static FrozenDictionary<string, MathTokenNode> BuildPrebuiltCommandTokens()
    {
        var dict = new Dictionary<string, MathTokenNode>(CommandToUnicode.Count + NamedFunctions.Count, StringComparer.Ordinal);
        foreach (KeyValuePair<string, string> kvp in CommandToUnicode)
        {
            if (NaryOperators.ContainsKey(kvp.Key))
            {
                continue;
            }

            MathTokenKind kind = IsUnicodeLetterGlyph(kvp.Value) ? MathTokenKind.Identifier : MathTokenKind.Operator;
            dict[kvp.Key] = new MathTokenNode(kvp.Value, kind);
        }

        foreach (string fn in NamedFunctions)
        {
            if (!NaryOperators.ContainsKey(fn))
            {
                dict[fn] = new MathTokenNode(fn, MathTokenKind.FunctionName);
            }
        }

        return dict.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static bool IsUnicodeLetterGlyph(string text)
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

    /// <summary>Twelve built-in classic Office mathematical presets.</summary>
    public static IReadOnlyList<MathEquationPreset> Presets { get; } =
    [
        new("quadratic", "Algebra", "Quadratic Formula", "一元二次方程式公式解",
            @"x = \frac{-b \pm \sqrt{b^2 - 4ac}}{2a}", "x = (-b ± √(b² - 4ac)) / 2a"),
        new("pythagorean", "Geometry", "Pythagorean Theorem", "畢氏定理",
            @"a^2 + b^2 = c^2", "a² + b² = c²"),
        new("circle_area", "Geometry", "Area of a Circle", "圓面積公式",
            @"A = \pi r^2", "A = πr²"),
        new("binomial", "Algebra", "Binomial Theorem", "二項式定理",
            @"(x + a)^n = \sum_{k=0}^{n} \binom{n}{k} x^k a^{n-k}", "(x + a)ⁿ = ∑ C(n,k) xᵏ aⁿ⁻ᵏ"),
        new("fourier", "Calculus", "Fourier Series", "傅立葉級數",
            @"f(x) = a_0 + \sum_{n=1}^{\infty} \left(a_n \cos \frac{n\pi x}{L} + b_n \sin \frac{n\pi x}{L}\right)", "f(x) = a₀ + ∑(aₙ cos + bₙ sin)"),
        new("taylor", "Calculus", "Taylor Series Expansion", "泰勒展開式",
            @"e^x = \sum_{n=0}^{\infty} \frac{x^n}{n!}", "eˣ = ∑ xⁿ / n!"),
        new("euler", "Analysis", "Euler's Identity", "歐拉恆等式",
            @"e^{i\pi} + 1 = 0", "e^(iπ) + 1 = 0"),
        new("gaussian", "Calculus", "Gaussian Integral", "高斯積分",
            @"\int_{-\infty}^{\infty} e^{-x^2} dx = \sqrt{\pi}", "∫ e^(-x²) dx = √π"),
        new("derivative_limit", "Calculus", "Definition of Derivative", "導數極限定義",
            @"f'(x) = \lim_{h \to 0} \frac{f(x+h) - f(x)}{h}", "f'(x) = lim(h→0) (f(x+h)-f(x))/h"),
        new("cauchy_schwarz", "LinearAlgebra", "Cauchy-Schwarz Inequality", "柯西-施瓦茨不等式",
            @"\left(\sum_{i=1}^{n} a_i b_i\right)^2 \leq \left(\sum_{i=1}^{n} a_i^2\right)\left(\sum_{i=1}^{n} b_i^2\right)", "(∑ aᵢbᵢ)² ≤ (∑ aᵢ²)(∑ bᵢ²)"),
        new("matrix_det", "LinearAlgebra", "2x2 Matrix Determinant", "二階矩陣行列式",
            @"\det \begin{bmatrix} a & b \\ c & d \end{bmatrix} = ad - bc", "det [a b; c d] = ad - bc"),
        new("piecewise", "Algebra", "Absolute Value Piecewise", "絕對值分段定義",
            @"|x| = \begin{cases} x, & x \geq 0 \\ -x, & x < 0 \end{cases}", "|x| = { x (x ≥ 0); -x (x < 0) }")
    ];

    /// <summary>Structural math snippets across 9 Office categories.</summary>
    public static IReadOnlyList<MathTemplateSnippet> StructureTemplates { get; } =
    [
        // 1. Fractions
        new("frac_bar", "Fractions", "Stacked Fraction", "堆疊分數", "a/b", @"\frac{a}{b}"),
        new("frac_skew", "Fractions", "Skewed Fraction", "斜線分數", "a⁄b", @"\tfrac{a}{b}"),
        new("frac_deriv", "Fractions", "Derivative dy/dx", "微分導數", "dy/dx", @"\frac{dy}{dx}"),
        new("frac_partial", "Fractions", "Partial Derivative", "偏微分", "∂f/∂x", @"\frac{\partial f}{\partial x}"),
        new("binom", "Fractions", "Binomial Coefficient", "二項式係數", "(n k)", @"\binom{n}{k}"),

        // 2. Scripts
        new("sup", "Scripts", "Superscript", "上標", "x²", @"x^{2}"),
        new("sub", "Scripts", "Subscript", "下標", "xₙ", @"x_{n}"),
        new("sub_sup", "Scripts", "Subscript & Superscript", "上下標", "xᵢ²", @"x_{i}^{2}"),

        // 3. Radicals
        new("sqrt", "Radicals", "Square Root", "平方根", "√x", @"\sqrt{x}"),
        new("nroot", "Radicals", "Nth Root", "n 次方根", "ⁿ√x", @"\sqrt[n]{x}"),
        new("sqrt_quad", "Radicals", "Discriminant", "判別式根號", "√(b²-4ac)", @"\sqrt{b^2 - 4ac}"),

        // 4. Integrals
        new("int_indef", "Integrals", "Indefinite Integral", "不定積分", "∫ f(x)dx", @"\int f(x)\,dx"),
        new("int_def", "Integrals", "Definite Integral", "定積分", "∫ₐᵇ", @"\int_{a}^{b} f(x)\,dx"),
        new("int_double", "Integrals", "Double Integral", "重積分", "∬", @"\iint_{D} f(x,y)\,dx\,dy"),
        new("int_contour", "Integrals", "Contour Integral", "環路積分", "∮", @"\oint_{C} \vec{F}\cdot d\vec{r}"),

        // 5. LargeOperators
        new("sum_lim", "LargeOperators", "Summation", "連加總和 ∑", "∑", @"\sum_{i=1}^{n} x_i"),
        new("prod_lim", "LargeOperators", "Product", "連乘積 ∏", "∏", @"\prod_{i=1}^{n} a_i"),
        new("union_lim", "LargeOperators", "Big Union", "大聯集 ⋃", "⋃", @"\bigcup_{i=1}^{n} A_i"),
        new("inter_lim", "LargeOperators", "Big Intersection", "大交集 ⋂", "⋂", @"\bigcap_{i=1}^{n} A_i"),

        // 6. Brackets
        new("paren", "Brackets", "Parentheses", "圓括號 ( )", "(x)", @"\left( x \right)"),
        new("bracket", "Brackets", "Square Brackets", "方括號 [ ]", "[x]", @"\left[ x \right]"),
        new("brace", "Brackets", "Curly Braces", "大括號 { }", "{x}", @"\left\{ x \right\}"),
        new("abs", "Brackets", "Absolute Value", "絕對值 | |", "|x|", @"\left| x \right|"),

        // 7. Functions
        new("lim", "Functions", "Limit", "極限 lim", "lim", @"\lim_{x \to 0} \frac{\sin x}{x} = 1"),
        new("log", "Functions", "Logarithm", "對數 log", "log", @"\log_{b}(x)"),
        new("sin_cos", "Functions", "Trigonometric Identity", "三角恆等式", "sin²+cos²", @"\sin^2\theta + \cos^2\theta = 1"),

        // 8. Matrices
        new("mat_2x2", "Matrices", "2x2 Matrix", "2×2 方陣", "[a b; c d]", @"\begin{bmatrix} a & b \\ c & d \end{bmatrix}"),
        new("mat_3x3", "Matrices", "3x3 Identity Matrix", "3×3 單位矩陣", "I₃", @"\begin{pmatrix} 1 & 0 & 0 \\ 0 & 1 & 0 \\ 0 & 0 & 1 \end{pmatrix}"),
        new("cases_2", "Matrices", "Piecewise Cases", "分段函式 cases", "{ a; b", @"\begin{cases} f(x), & x \geq 0 \\ g(x), & x < 0 \end{cases}"),

        // 9. Accents
        new("acc_hat", "Accents", "Hat", "尖帽記號 â", "â", @"\hat{x}"),
        new("acc_vec", "Accents", "Vector Arrow", "向量箭頭 v⃗", "v⃗", @"\vec{v}"),
        new("acc_bar", "Accents", "Mean Bar", "平均值橫槓 x̄", "x̄", @"\bar{x}"),
        new("acc_dot", "Accents", "Time Derivative Dot", "一點導數 ẋ", "ẋ", @"\dot{x}"),
        new("acc_tilde", "Accents", "Tilde", "波浪記號 x̃", "x̃", @"\tilde{x}")
    ];

    /// <summary>Quick symbols organized across 4 Office symbol palette categories.</summary>
    public static IReadOnlyList<MathSymbolEntry> Symbols { get; } =
    [
        // BasicMath
        new("BasicMath", "±", @"\pm", "Plus-Minus", "正負號"),
        new("BasicMath", "×", @"\times", "Multiplication", "乘號"),
        new("BasicMath", "÷", @"\div", "Division", "除號"),
        new("BasicMath", "·", @"\cdot", "Dot Product", "點乘"),
        new("BasicMath", "≠", @"\neq", "Not Equal", "不等於"),
        new("BasicMath", "≤", @"\leq", "Less or Equal", "小於等於"),
        new("BasicMath", "≥", @"\geq", "Greater or Equal", "大於等於"),
        new("BasicMath", "≈", @"\approx", "Approximately Equal", "約等於"),
        new("BasicMath", "≡", @"\equiv", "Identical", "恆等於"),
        new("BasicMath", "∞", @"\infty", "Infinity", "無窮大"),
        new("BasicMath", "°", @"\deg", "Degree", "度"),

        // GreekLetters
        new("GreekLetters", "α", @"\alpha", "Alpha", "Alpha"),
        new("GreekLetters", "β", @"\beta", "Beta", "Beta"),
        new("GreekLetters", "γ", @"\gamma", "Gamma", "Gamma"),
        new("GreekLetters", "δ", @"\delta", "Delta", "Delta"),
        new("GreekLetters", "θ", @"\theta", "Theta", "Theta"),
        new("GreekLetters", "λ", @"\lambda", "Lambda", "Lambda"),
        new("GreekLetters", "μ", @"\mu", "Mu", "Mu"),
        new("GreekLetters", "π", @"\pi", "Pi", "圓周率 Pi"),
        new("GreekLetters", "σ", @"\sigma", "Sigma", "Sigma"),
        new("GreekLetters", "φ", @"\varphi", "Phi", "Phi"),
        new("GreekLetters", "ω", @"\omega", "Omega", "Omega"),
        new("GreekLetters", "Δ", @"\Delta", "Uppercase Delta", "大寫 Delta"),
        new("GreekLetters", "Σ", @"\Sigma", "Uppercase Sigma", "大寫 Sigma"),
        new("GreekLetters", "Ω", @"\Omega", "Uppercase Omega", "大寫 Omega"),

        // OperatorsAndRelations
        new("OperatorsAndRelations", "∂", @"\partial", "Partial Differential", "偏微分"),
        new("OperatorsAndRelations", "∇", @"\nabla", "Nabla / Gradient", "梯度算子"),
        new("OperatorsAndRelations", "∝", @"\propto", "Proportional To", "正比於"),
        new("OperatorsAndRelations", "⊥", @"\perp", "Perpendicular", "垂直"),
        new("OperatorsAndRelations", "∥", @"\parallel", "Parallel", "平行"),
        new("OperatorsAndRelations", "∠", @"\angle", "Angle", "角度"),
        new("OperatorsAndRelations", "⊕", @"\oplus", "Direct Sum", "直和"),
        new("OperatorsAndRelations", "⊗", @"\otimes", "Tensor Product", "張量積"),
        new("OperatorsAndRelations", "∴", @"\therefore", "Therefore", "所以"),
        new("OperatorsAndRelations", "∵", @"\because", "Because", "因為"),

        // ArrowsAndSets
        new("ArrowsAndSets", "→", @"\to", "Right Arrow", "右箭頭"),
        new("ArrowsAndSets", "←", @"\leftarrow", "Left Arrow", "左箭頭"),
        new("ArrowsAndSets", "↔", @"\leftrightarrow", "Bidirectional Arrow", "雙向箭頭"),
        new("ArrowsAndSets", "⇒", @"\Rightarrow", "Implies", "蘊含 / 推出"),
        new("ArrowsAndSets", "⇔", @"\Leftrightarrow", "If and Only If", "若且唯若"),
        new("ArrowsAndSets", "∈", @"\in", "Element Of", "屬於"),
        new("ArrowsAndSets", "∉", @"\notin", "Not Element Of", "不屬於"),
        new("ArrowsAndSets", "⊂", @"\subset", "Subset", "真子集"),
        new("ArrowsAndSets", "⊆", @"\subseteq", "Subset or Equal", "子集"),
        new("ArrowsAndSets", "∪", @"\cup", "Union", "聯集"),
        new("ArrowsAndSets", "∩", @"\cap", "Intersection", "交集"),
        new("ArrowsAndSets", "∀", @"\forall", "For All", "全稱量詞"),
        new("ArrowsAndSets", "∃", @"\exists", "Exists", "存在量詞"),
        new("ArrowsAndSets", "∅", @"\emptyset", "Empty Set", "空集合")
    ];

    private static FrozenDictionary<string, string> BuildReverseSymbolMap()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        // Deterministic insertion preferring standard canonical names first
        string[] preferredKeys =
        [
            "alpha", "beta", "gamma", "delta", "epsilon", "zeta", "eta", "theta", "iota", "kappa",
            "lambda", "mu", "nu", "xi", "pi", "rho", "sigma", "tau", "upsilon", "varphi", "chi", "psi", "omega",
            "Gamma", "Delta", "Theta", "Lambda", "Xi", "Pi", "Sigma", "Upsilon", "Phi", "Psi", "Omega",
            "pm", "mp", "times", "div", "cdot", "neq", "leq", "geq", "approx", "equiv", "propto",
            "infty", "partial", "nabla", "cdots", "vdots", "ddots", "in", "notin", "subset", "subseteq",
            "supset", "supseteq", "cup", "cap", "emptyset", "forall", "exists", "neg", "land", "lor",
            "therefore", "because", "angle", "perp", "parallel", "deg", "to", "leftarrow", "leftrightarrow",
            "Rightarrow", "Leftarrow", "Leftrightarrow", "mapsto", "oplus", "otimes",
            "sum", "prod", "int", "iint", "iiint", "oint", "bigcup", "bigcap"
        ];

        for (int i = 0; i < preferredKeys.Length; i++)
        {
            string cmd = preferredKeys[i];
            if (CommandToUnicode.TryGetValue(cmd, out string? glyph))
            {
                map.TryAdd(glyph, "\\" + cmd);
            }
        }

        return map.ToFrozenDictionary(StringComparer.Ordinal);
    }
}
