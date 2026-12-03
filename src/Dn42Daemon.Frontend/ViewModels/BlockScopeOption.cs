using Dn42Daemon.Contracts.Models;

namespace Dn42Daemon.Frontend.ViewModels;

/// <summary>Represents a scope available in the Bird block editor.</summary>
/// <param name="Value">The scope in which to store the block.</param>
/// <param name="Label">The label displayed in the scope selector.</param>
public sealed record BlockScopeOption(BirdBlockScope Value, string Label);
