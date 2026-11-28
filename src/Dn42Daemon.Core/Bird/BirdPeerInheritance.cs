namespace Dn42Daemon.Core.Bird;

/// <summary>Resolves BGP inheritance from the active BIRD configuration blocks of a node.</summary>
public sealed class BirdPeerInheritance
{
    /// <summary>Stores declarations by BIRD symbol. A null value indicates an ambiguous definition.</summary>
    private readonly Dictionary<string, string?> _declarations = new(StringComparer.Ordinal);

    /// <summary>Indexes named BGP templates and protocols in the supplied configuration blocks.</summary>
    /// <param name="blocks">The active BIRD configuration fragments.</param>
    /// <exception cref="ArgumentNullException">The supplied blocks are null.</exception>
    public BirdPeerInheritance(IEnumerable<string> blocks)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        var names = new List<string>();
        foreach (var block in blocks)
        {
            foreach (var segment in BirdConfigTextParser.ParseTopLevel(block))
            {
                var declaredNames = BirdPeerConfigParser.GetInheritanceNames(segment.Content);
                if (declaredNames is not [var name])
                {
                    continue;
                }

                var symbol = name.Trim('\'');
                if (_declarations.TryAdd(symbol, segment.Content))
                {
                    names.Add(name);
                }
                else
                {
                    _declarations[symbol] = null;
                }
            }
        }

        Names = names.AsReadOnly();
    }

    /// <summary>Gets the declared names with their original BIRD spelling.</summary>
    public IReadOnlyList<string> Names { get; }

    /// <summary>Computes effective fields for display while preserving the editable peer source.</summary>
    /// <param name="peer">The peer containing the explicit fields and optional parent reference.</param>
    /// <returns>The effective fields, or the explicit peer when its inheritance cannot be resolved.</returns>
    /// <exception cref="ArgumentNullException">The supplied peer is null.</exception>
    public BirdPeerDefinition Resolve(BirdPeerDefinition peer)
    {
        ArgumentNullException.ThrowIfNull(peer);
        return BirdPeerConfigParser.ResolveInheritance(peer, _declarations);
    }
}
