using Dn42Daemon.Contracts.Models;

namespace Dn42Daemon.Core.Bird;

/// <summary>Orders whole BIRD blocks by unambiguous references to names declared in other blocks.</summary>
internal static class BirdBlockReferenceOrder
{
    /// <summary>Sorts blocks by dependencies, using the configured order to break ties.</summary>
    /// <param name="entries">The enabled blocks and their expanded contents in configured order.</param>
    /// <returns>The indices of the blocks in dependency order.</returns>
    /// <exception cref="BirdConfigurationException">The blocks have cyclic references.</exception>
    internal static List<int> Sort(IReadOnlyList<(BirdBlockDescriptor Block, string Content)> entries)
    {
        var parsed = entries.Select(static entry => BirdConfigSyntaxChecker.Analyze(entry.Content)).ToArray();
        var definitions = new Dictionary<string, (int Block, BirdSymbolKind Kind)>(StringComparer.Ordinal);
        var ambiguous = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < parsed.Length; index++)
        {
            foreach (var symbol in parsed[index].Symbols)
            {
                var name = symbol.Name.Trim('\'');
                if (!definitions.TryAdd(name, (index, symbol.Kind)))
                {
                    ambiguous.Add(name);
                }
            }
        }

        var dependents = parsed.Select(static _ => new List<int>()).ToArray();
        var pending = new int[parsed.Length];
        var ready = new PriorityQueue<int, int>();
        for (var index = 0; index < parsed.Length; index++)
        {
            var tokens = parsed[index].Tokens.Where(static token => !token.IsTrivia).ToArray();
            var localNames = GetLocalNames(tokens);
            var used = new HashSet<int>();
            for (var position = 0; position < tokens.Length; position++)
            {
                var token = tokens[position];
                if (token.Kind is not (BirdSyntaxTokenKind.Identifier or BirdSyntaxTokenKind.Constant))
                {
                    continue;
                }

                var name = token.Text.Trim('\'');
                if (definitions.TryGetValue(name, out var owner) && owner.Block != index &&
                    !ambiguous.Contains(name) && !localNames.Contains(name) &&
                    IsReference(tokens, position, owner.Kind))
                {
                    used.Add(owner.Block);
                }
            }

            foreach (var dependency in used)
            {
                dependents[dependency].Add(index);
            }

            pending[index] = used.Count;
            if (pending[index] == 0)
            {
                ready.Enqueue(index, index);
            }
        }

        var ordered = new List<int>(entries.Count);
        while (ready.TryDequeue(out var next, out _))
        {
            ordered.Add(next);
            foreach (var dependent in dependents[next])
            {
                pending[dependent]--;
                if (pending[dependent] == 0)
                {
                    ready.Enqueue(dependent, dependent);
                }
            }
        }

        if (ordered.Count != entries.Count)
        {
            var blocked = entries.Where((_, index) => pending[index] > 0).Select(static entry => entry.Block.Id);
            throw new BirdConfigurationException(
                $"Cyclic BIRD block dependencies prevent ordering: {string.Join(", ", blocked)}.");
        }

        return ordered;
    }

    /// <summary>Finds declaration names that may shadow global names inside the same block.</summary>
    /// <param name="tokens">The significant tokens of the expanded block.</param>
    /// <returns>The local names to exclude from dependency inference.</returns>
    private static HashSet<string> GetLocalNames(BirdSyntaxToken[] tokens)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 1; index + 1 < tokens.Length; index++)
        {
            var previous = tokens[index - 1];
            if (previous.Kind == BirdSyntaxTokenKind.Type &&
                tokens[index].Kind is BirdSyntaxTokenKind.Identifier or BirdSyntaxTokenKind.Constant &&
                tokens[index + 1].Text is ";" or "," or ")" or "=")
            {
                names.Add(tokens[index].Text.Trim('\''));
            }
        }

        return names;
    }

    /// <summary>Checks whether a token is used in a context that can reference the declared symbol.</summary>
    /// <param name="tokens">The significant tokens of the expanded block.</param>
    /// <param name="position">The candidate reference position.</param>
    /// <param name="kind">The declaration kind of the symbol.</param>
    /// <returns>Whether the token can be a reference of this kind.</returns>
    private static bool IsReference(BirdSyntaxToken[] tokens, int position, BirdSymbolKind kind)
    {
        var previous = position > 0 ? tokens[position - 1].Text : null;
        var next = position + 1 < tokens.Length ? tokens[position + 1].Text : null;
        return kind switch
        {
            BirdSymbolKind.Function => next == "(" && previous is not ("." or "function"),
            BirdSymbolKind.Filter => previous == "filter",
            BirdSymbolKind.Template or BirdSymbolKind.Protocol => previous == "from",
            _ => previous != "."
        };
    }
}
