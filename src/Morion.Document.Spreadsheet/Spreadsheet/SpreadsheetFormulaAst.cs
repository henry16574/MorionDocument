using System.Collections.Generic;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Categorizes lexical tokens produced by <see cref="SpreadsheetFormulaParser.Tokenize(string)"/>.
/// </summary>
public enum FormulaTokenKind
{
    /// <summary>End of token stream.</summary>
    End = 0,

    /// <summary>Numeric literal (integer, decimal, or scientific notation).</summary>
    Number = 1,

    /// <summary>Double-quoted text literal with unescaped <c>""</c> sequences.</summary>
    String = 2,

    /// <summary>Excel error literal such as <c>#DIV/0!</c>, <c>#N/A</c>, <c>#SPILL!</c>, or <c>#GETTING_DATA</c>.</summary>
    Error = 3,

    /// <summary>Unquoted identifier (cell reference, column letter, row ref with <c>$</c>, function name, sheet name, boolean, or defined name).</summary>
    Identifier = 4,

    /// <summary>Single-quoted worksheet or 3D sheet range identifier with unescaped <c>''</c> sequences.</summary>
    QuotedIdentifier = 5,

    /// <summary>Bracketed Excel Table structured reference specifier (for example <c>[Amount]</c>, <c>[@Qty]</c>, or <c>[[#Headers],[Col1]:[Col3]]</c>).</summary>
    StructuredRef = 6,

    /// <summary>Addition or unary plus operator (<c>+</c>).</summary>
    Plus = 7,

    /// <summary>Subtraction or unary minus operator (<c>-</c>).</summary>
    Minus = 8,

    /// <summary>Multiplication operator (<c>*</c>).</summary>
    Multiply = 9,

    /// <summary>Division operator (<c>/</c>).</summary>
    Divide = 10,

    /// <summary>Exponentiation operator (<c>^</c>).</summary>
    Power = 11,

    /// <summary>String concatenation operator (<c>&amp;</c>).</summary>
    Concat = 12,

    /// <summary>Postfix percentage operator (<c>%</c>).</summary>
    Percent = 13,

    /// <summary>Equality comparison operator (<c>=</c>).</summary>
    Equal = 14,

    /// <summary>Inequality comparison operator (<c>&lt;&gt;</c>).</summary>
    NotEqual = 15,

    /// <summary>Less-than comparison operator (<c>&lt;</c>).</summary>
    Less = 16,

    /// <summary>Less-than-or-equal comparison operator (<c>&lt;=</c>).</summary>
    LessEqual = 17,

    /// <summary>Greater-than comparison operator (<c>&gt;</c>).</summary>
    Greater = 18,

    /// <summary>Greater-than-or-equal comparison operator (<c>&gt;=</c>).</summary>
    GreaterEqual = 19,

    /// <summary>Opening parenthesis (<c>(</c>).</summary>
    LeftParen = 20,

    /// <summary>Closing parenthesis (<c>)</c>).</summary>
    RightParen = 21,

    /// <summary>Opening array literal brace (<c>{</c>).</summary>
    LeftBrace = 22,

    /// <summary>Closing array literal brace (<c>}</c>).</summary>
    RightBrace = 23,

    /// <summary>Comma separator or union operator (<c>,</c>).</summary>
    Comma = 24,

    /// <summary>Array literal row separator (<c>;</c>).</summary>
    Semicolon = 25,

    /// <summary>Range operator (<c>:</c>).</summary>
    Colon = 26,

    /// <summary>Worksheet separator (<c>!</c>).</summary>
    Bang = 27,

    /// <summary>Dynamic array spill range postfix operator (<c>#</c>).</summary>
    Hash = 28,

    /// <summary>Implicit intersection prefix operator (<c>@</c>).</summary>
    At = 29,

    /// <summary>Range intersection whitespace operator (<c> </c>).</summary>
    Space = 30,

    /// <summary>Unrecognized or malformed lexical token.</summary>
    Unknown = 31
}

/// <summary>
/// Represents a single lexical token within an Excel formula string.
/// </summary>
public readonly record struct FormulaToken(
    FormulaTokenKind Kind,
    string Text,
    int Start,
    int Length,
    double NumberValue = 0);

/// <summary>
/// Identifies the row scope of an Excel Table structured reference.
/// </summary>
public enum StructuredRefScope
{
    /// <summary>Default table data rows (excluding header and totals rows).</summary>
    DefaultData = 0,

    /// <summary>Table header row (<c>#Headers</c>).</summary>
    Headers = 1,

    /// <summary>Explicit table data rows (<c>#Data</c>).</summary>
    Data = 2,

    /// <summary>Table totals row (<c>#Totals</c>).</summary>
    Totals = 3,

    /// <summary>Entire table including headers, data, and totals (<c>#All</c>).</summary>
    All = 4,

    /// <summary>Current formula row within the table (<c>@</c> or <c>#This Row</c>).</summary>
    ThisRow = 5,

    /// <summary>Combined table header row and data rows (<c>[#Headers],[#Data]</c>).</summary>
    HeadersAndData = 6,

    /// <summary>Combined table data rows and totals row (<c>[#Data],[#Totals]</c>).</summary>
    DataAndTotals = 7,

    /// <summary>Invalid or non-contiguous structured scope combination (for example <c>[#Headers],[#Totals]</c>).</summary>
    Invalid = 8
}

/// <summary>
/// Identifies unary operators in an Excel formula AST.
/// </summary>
public enum FormulaUnaryOperator
{
    /// <summary>Unary plus (<c>+x</c>).</summary>
    Plus = 0,

    /// <summary>Unary negation (<c>-x</c>).</summary>
    Minus = 1,

    /// <summary>Postfix percentage (<c>x%</c>).</summary>
    Percent = 2
}

/// <summary>
/// Identifies binary operators in an Excel formula AST.
/// </summary>
public enum FormulaBinaryOperator
{
    /// <summary>Addition (<c>+</c>).</summary>
    Add = 0,

    /// <summary>Subtraction (<c>-</c>).</summary>
    Subtract = 1,

    /// <summary>Multiplication (<c>*</c>).</summary>
    Multiply = 2,

    /// <summary>Division (<c>/</c>).</summary>
    Divide = 3,

    /// <summary>Exponentiation (<c>^</c>).</summary>
    Power = 4,

    /// <summary>String concatenation (<c>&amp;</c>).</summary>
    Concat = 5,

    /// <summary>Equality comparison (<c>=</c>).</summary>
    Equal = 6,

    /// <summary>Inequality comparison (<c>&lt;&gt;</c>).</summary>
    NotEqual = 7,

    /// <summary>Less-than comparison (<c>&lt;</c>).</summary>
    Less = 8,

    /// <summary>Less-than-or-equal comparison (<c>&lt;=</c>).</summary>
    LessEqual = 9,

    /// <summary>Greater-than comparison (<c>&gt;</c>).</summary>
    Greater = 10,

    /// <summary>Greater-than-or-equal comparison (<c>&gt;=</c>).</summary>
    GreaterEqual = 11,

    /// <summary>Dynamic reference range operator (<c>:</c>).</summary>
    Range = 12,

    /// <summary>Reference intersection operator (space).</summary>
    Intersection = 13
}

/// <summary>
/// Base type for all immutable AST nodes produced by <see cref="SpreadsheetFormulaParser"/>.
/// </summary>
public abstract record FormulaExpression;

/// <summary>
/// Constant scalar literal (number, text, boolean, or empty).
/// </summary>
public sealed record FormulaLiteralExpression(FormulaValue Value) : FormulaExpression;

/// <summary>
/// Excel error literal node such as <c>#N/A</c> or <c>#REF!</c>.
/// </summary>
public sealed record FormulaErrorExpression(string ErrorCode) : FormulaExpression;

/// <summary>
/// Two-dimensional inline array literal node such as <c>{1,2,3;4,5,6}</c>.
/// </summary>
public sealed record FormulaArrayLiteralExpression(IReadOnlyList<IReadOnlyList<FormulaExpression>> Rows) : FormulaExpression;

/// <summary>
/// Single-cell or 3D sheet cell reference node (for example <c>A1</c>, <c>$B$2</c>, or <c>Sheet1:Sheet3!A1</c>).
/// </summary>
public sealed record FormulaCellReferenceExpression(
    string? StartSheet,
    string? EndSheet,
    int Row1Based,
    int Column1Based,
    bool IsRowAbsolute,
    bool IsColumnAbsolute) : FormulaExpression;

/// <summary>
/// Rectangular cell range, 3D sheet range, full-column (<c>A:C</c>), or full-row (<c>1:5</c>) reference node.
/// </summary>
public sealed record FormulaRangeReferenceExpression(
    string? StartSheet,
    string? EndSheet,
    int StartRow,
    int StartColumn,
    int EndRow,
    int EndColumn,
    bool IsFullColumn = false,
    bool IsFullRow = false) : FormulaExpression;

/// <summary>
/// Defined name, lexical variable (<c>LET</c>/<c>LAMBDA</c>), or sheet-scoped name reference node.
/// </summary>
public sealed record FormulaNameExpression(string Name, string? SheetName = null) : FormulaExpression;

/// <summary>
/// Excel Table structured reference node (for example <c>Sales[Amount]</c>, <c>[@Qty]</c>, or <c>Sales[[#Headers],[A]:[C]]</c>).
/// </summary>
public sealed record FormulaStructuredReferenceExpression(
    string? TableName,
    string RawSpec,
    string? ColumnStart,
    string? ColumnEnd,
    StructuredRefScope Scope) : FormulaExpression;

/// <summary>
/// Dynamic array spill range reference node (<c>anchor#</c>).
/// </summary>
public sealed record FormulaSpillRangeExpression(FormulaExpression Anchor) : FormulaExpression;

/// <summary>
/// Implicit intersection operator node (<c>@operand</c> or <c>_xlfn.SINGLE(operand)</c>).
/// </summary>
public sealed record FormulaImplicitIntersectionExpression(FormulaExpression Operand) : FormulaExpression;

/// <summary>
/// Unary operator node (<c>+</c>, <c>-</c>, or postfix <c>%</c>).
/// </summary>
public sealed record FormulaUnaryExpression(FormulaUnaryOperator Operator, FormulaExpression Operand) : FormulaExpression;

/// <summary>
/// Binary operator node (arithmetic, concatenation, comparison, dynamic range, or intersection).
/// </summary>
public sealed record FormulaBinaryExpression(
    FormulaBinaryOperator Operator,
    FormulaExpression Left,
    FormulaExpression Right) : FormulaExpression;

/// <summary>
/// Multi-area reference union node such as <c>(A1:B2, D1:E2)</c>.
/// </summary>
public sealed record FormulaUnionExpression(IReadOnlyList<FormulaExpression> Areas) : FormulaExpression;

/// <summary>
/// Built-in or lexical function call node with normalized canonical <see cref="FunctionName"/> and original <see cref="RawFunctionName"/>.
/// </summary>
public sealed record FormulaFunctionCallExpression(
    string FunctionName,
    string RawFunctionName,
    IReadOnlyList<FormulaExpression> Arguments) : FormulaExpression;

/// <summary>
/// Placeholder node representing an explicitly omitted argument in a function or lambda call (for example <c>INDEX(A1:C3,,2)</c>).
/// </summary>
public sealed record FormulaOmittedArgumentExpression : FormulaExpression
{
    /// <summary>Gets a reusable singleton instance of <see cref="FormulaOmittedArgumentExpression"/>.</summary>
    public static FormulaOmittedArgumentExpression Instance { get; } = new();
}

/// <summary>
/// Chained invocation node such as <c>LAMBDA(x,x*2)(5)</c> or invoking a dynamically returned callable.
/// </summary>
public sealed record FormulaInvokeExpression(
    FormulaExpression Callee,
    IReadOnlyList<FormulaExpression> Arguments) : FormulaExpression;

/// <summary>
/// Represents the complete result of parsing an Excel formula string into tokens and an immutable AST.
/// </summary>
public sealed record FormulaParseResult(
    bool Success,
    FormulaExpression? Root,
    IReadOnlyList<FormulaToken> Tokens,
    string? ErrorMessage,
    int ErrorPosition);
