namespace Dn42Daemon.Core.Bird
{
    /// <summary>
    /// Defines the bird syntax token kind values.
    /// </summary>
    public enum BirdSyntaxTokenKind
    {
        /// <summary>
        /// Represents the whitespace value.
        /// </summary>
        Whitespace,
        /// <summary>
        /// Represents the comment value.
        /// </summary>
        Comment,
        /// <summary>
        /// Represents the keyword value.
        /// </summary>
        Keyword,
        /// <summary>
        /// Represents the type value.
        /// </summary>
        Type,
        /// <summary>
        /// Represents the builtin value.
        /// </summary>
        Builtin,
        /// <summary>
        /// Represents the attribute value.
        /// </summary>
        Attribute,
        /// <summary>
        /// Represents the constant value.
        /// </summary>
        Constant,
        /// <summary>
        /// Represents the identifier value.
        /// </summary>
        Identifier,
        /// <summary>
        /// Represents the number value.
        /// </summary>
        Number,
        /// <summary>
        /// Represents the ip address value.
        /// </summary>
        IpAddress,
        /// <summary>
        /// Represents the prefix value.
        /// </summary>
        Prefix,
        /// <summary>
        /// Represents the string literal value.
        /// </summary>
        StringLiteral,
        /// <summary>
        /// Represents the operator value.
        /// </summary>
        Operator,
        /// <summary>
        /// Represents the punctuation value.
        /// </summary>
        Punctuation,
        /// <summary>
        /// Represents the unknown value.
        /// </summary>
        Unknown,
        /// <summary>
        /// Represents the variable value.
        /// </summary>
        Variable
    }

    /// <summary>
    /// Represents the Bird syntax token.
    /// </summary>
    public sealed class BirdSyntaxToken
    {
        /// <summary>
        /// Gets or initializes the kind.
        /// </summary>
        public BirdSyntaxTokenKind Kind { get; init; }

        /// <summary>
        /// Gets or initializes the start.
        /// </summary>
        public int Start { get; init; }

        /// <summary>
        /// Gets or initializes the length.
        /// </summary>
        public int Length { get; init; }

        /// <summary>
        /// Gets or initializes the line.
        /// </summary>
        public int Line { get; init; }

        /// <summary>
        /// Gets or initializes the column.
        /// </summary>
        public int Column { get; init; }

        /// <summary>
        /// Gets or initializes the text.
        /// </summary>
        public string Text { get; init; } = string.Empty;

        /// <summary>
        /// Gets the end.
        /// </summary>
        public int End => Start + Length;

        /// <summary>
        /// Gets the is trivia.
        /// </summary>
        public bool IsTrivia => Kind is BirdSyntaxTokenKind.Whitespace or BirdSyntaxTokenKind.Comment;
    }

    /// <summary>
    /// Defines the bird syntax severity values.
    /// </summary>
    public enum BirdSyntaxSeverity
    {
        /// <summary>
        /// Represents the error value.
        /// </summary>
        Error,
        /// <summary>
        /// Represents the warning value.
        /// </summary>
        Warning
    }

    /// <summary>
    /// Represents the Bird syntax diagnostic.
    /// </summary>
    public sealed class BirdSyntaxDiagnostic
    {
        /// <summary>
        /// Gets or initializes the severity.
        /// </summary>
        public BirdSyntaxSeverity Severity { get; init; }

        /// <summary>
        /// Gets or initializes the message.
        /// </summary>
        public required string Message { get; init; }

        /// <summary>
        /// Gets or initializes the line.
        /// </summary>
        public int Line { get; init; }

        /// <summary>
        /// Gets or initializes the column.
        /// </summary>
        public int Column { get; init; }

        /// <summary>
        /// Gets or initializes the length.
        /// </summary>
        public int Length { get; init; }

        /// <summary>
        /// Gets or initializes the code.
        /// </summary>
        public string? Code { get; init; }

        /// <summary>
        /// Gets the is error.
        /// </summary>
        public bool IsError => Severity == BirdSyntaxSeverity.Error;

        /// <summary>
        /// Gets the is warning.
        /// </summary>
        public bool IsWarning => Severity == BirdSyntaxSeverity.Warning;

        /// <summary>
        /// Gets the severity label.
        /// </summary>
        public string SeverityLabel => IsError ? "错误" : "警告";

        /// <summary>
        /// Gets the location label.
        /// </summary>
        public string LocationLabel => $"{Line}:{Column}";

        /// <summary>
        /// Gets the display label.
        /// </summary>
        public string DisplayLabel => $"{SeverityLabel} {LocationLabel}";
    }

    /// <summary>
    /// Defines the bird symbol kind values.
    /// </summary>
    public enum BirdSymbolKind
    {
        /// <summary>
        /// Represents the define value.
        /// </summary>
        Define,
        /// <summary>
        /// Represents the function value.
        /// </summary>
        Function,
        /// <summary>
        /// Represents the filter value.
        /// </summary>
        Filter,
        /// <summary>
        /// Represents the protocol value.
        /// </summary>
        Protocol,
        /// <summary>
        /// Represents the template value.
        /// </summary>
        Template,
        /// <summary>
        /// Represents the table value.
        /// </summary>
        Table,
        /// <summary>
        /// Represents the roa value.
        /// </summary>
        Roa,
        /// <summary>
        /// Represents the rpki value.
        /// </summary>
        Rpki
    }

    /// <summary>
    /// Represents the Bird declared symbol.
    /// </summary>
    public sealed class BirdDeclaredSymbol
    {
        /// <summary>
        /// Gets or initializes the name.
        /// </summary>
        public required string Name { get; init; }

        /// <summary>
        /// Gets or initializes the kind.
        /// </summary>
        public BirdSymbolKind Kind { get; init; }

        /// <summary>
        /// Gets or initializes the line.
        /// </summary>
        public int Line { get; init; }

        /// <summary>
        /// Gets or initializes the column.
        /// </summary>
        public int Column { get; init; }
    }

    /// <summary>
    /// Represents the Bird syntax result.
    /// </summary>
    public sealed class BirdSyntaxResult
    {
        /// <summary>
        /// Gets or initializes the tokens.
        /// </summary>
        public IReadOnlyList<BirdSyntaxToken> Tokens { get; init; } = [];

        /// <summary>
        /// Gets or initializes the diagnostics.
        /// </summary>
        public IReadOnlyList<BirdSyntaxDiagnostic> Diagnostics { get; init; } = [];

        /// <summary>
        /// Gets or initializes the symbols.
        /// </summary>
        public IReadOnlyList<BirdDeclaredSymbol> Symbols { get; init; } = [];

        /// <summary>
        /// Gets the error count.
        /// </summary>
        public int ErrorCount => Diagnostics.Count(static diagnostic => diagnostic.Severity == BirdSyntaxSeverity.Error);

        /// <summary>
        /// Gets the warning count.
        /// </summary>
        public int WarningCount => Diagnostics.Count(static diagnostic => diagnostic.Severity == BirdSyntaxSeverity.Warning);

        /// <summary>
        /// Gets the is valid.
        /// </summary>
        public bool IsValid => ErrorCount == 0;
    }
}
