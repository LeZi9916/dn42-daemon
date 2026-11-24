namespace Dn42Daemon.Core.Bird
{
    public enum BirdSyntaxTokenKind
    {
        Whitespace,
        Comment,
        Keyword,
        Type,
        Builtin,
        Attribute,
        Constant,
        Identifier,
        Number,
        IpAddress,
        Prefix,
        StringLiteral,
        Operator,
        Punctuation,
        Unknown,
        Variable
    }

    public sealed class BirdSyntaxToken
    {
        public BirdSyntaxTokenKind Kind { get; init; }

        public int Start { get; init; }

        public int Length { get; init; }

        public int Line { get; init; }

        public int Column { get; init; }

        public string Text { get; init; } = string.Empty;

        public int End => Start + Length;

        public bool IsTrivia => Kind is BirdSyntaxTokenKind.Whitespace or BirdSyntaxTokenKind.Comment;
    }

    public enum BirdSyntaxSeverity
    {
        Error,
        Warning
    }

    public sealed class BirdSyntaxDiagnostic
    {
        public BirdSyntaxSeverity Severity { get; init; }

        public required string Message { get; init; }

        public int Line { get; init; }

        public int Column { get; init; }

        public int Length { get; init; }

        public string? Code { get; init; }

        public bool IsError => Severity == BirdSyntaxSeverity.Error;

        public bool IsWarning => Severity == BirdSyntaxSeverity.Warning;

        public string SeverityLabel => IsError ? "错误" : "警告";

        public string LocationLabel => $"{Line}:{Column}";

        public string DisplayLabel => $"{SeverityLabel} {LocationLabel}";
    }

    public enum BirdSymbolKind
    {
        Define,
        Function,
        Filter,
        Protocol,
        Template,
        Table,
        Roa,
        Rpki
    }

    public sealed class BirdDeclaredSymbol
    {
        public required string Name { get; init; }

        public BirdSymbolKind Kind { get; init; }

        public int Line { get; init; }

        public int Column { get; init; }
    }

    public sealed class BirdSyntaxResult
    {
        public IReadOnlyList<BirdSyntaxToken> Tokens { get; init; } = [];

        public IReadOnlyList<BirdSyntaxDiagnostic> Diagnostics { get; init; } = [];

        public IReadOnlyList<BirdDeclaredSymbol> Symbols { get; init; } = [];

        public int ErrorCount => Diagnostics.Count(static diagnostic => diagnostic.Severity == BirdSyntaxSeverity.Error);

        public int WarningCount => Diagnostics.Count(static diagnostic => diagnostic.Severity == BirdSyntaxSeverity.Warning);

        public bool IsValid => ErrorCount == 0;
    }
}
