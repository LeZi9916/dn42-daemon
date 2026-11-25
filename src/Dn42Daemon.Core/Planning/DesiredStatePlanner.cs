using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using System.Globalization;

namespace Dn42Daemon.Core.Planning
{
    /// <summary>
    /// Computes a deterministic diff between the applied <see cref="StateSnapshot"/> and an
    /// <see cref="ApplyManifest"/>. The planner is pure: it never touches the filesystem, the network,
    /// or the process table. All content is supplied through <see cref="PlannerContext.BlobResolver"/>
    /// or <see cref="ApplyManifest.Blobs"/>.
    /// </summary>
    public static class DesiredStatePlanner
    {
        /// <summary>
        /// Defines the default bird root constant.
        /// </summary>
        public const string DefaultBirdRoot = "/etc/bird";

        /// <summary>
        /// Defines the default bird config file constant.
        /// </summary>
        public const string DefaultBirdConfigFile = "bird.conf";

        /// <summary>
        /// Performs the plan operation.
        /// </summary>
        /// <param name="current">The current.</param>
        /// <param name="manifest">The manifest.</param>
        /// <param name="blobResolver">The blob resolver.</param>
        /// <param name="birdRoot">The bird root.</param>
        /// <param name="birdConfigFile">The bird config file.</param>
        /// <returns>The result of the operation.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public static PlanResult Plan(
            StateSnapshot? current,
            ApplyManifest manifest,
            Func<string, byte[]?>? blobResolver = null,
            string? birdRoot = null,
            string? birdConfigFile = null)
        {
            ArgumentNullException.ThrowIfNull(manifest);

            var context = new PlannerContext
            {
                Current = current,
                Manifest = manifest,
                BlobResolver = blobResolver,
                BirdRoot = string.IsNullOrWhiteSpace(birdRoot) ? DefaultBirdRoot : birdRoot,
                BirdConfigFile = string.IsNullOrWhiteSpace(birdConfigFile) ? DefaultBirdConfigFile : birdConfigFile
            };

            return Plan(context);
        }

        /// <summary>
        /// Performs the plan operation.
        /// </summary>
        /// <param name="context">The context.</param>
        /// <returns>The result of the operation.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public static PlanResult Plan(PlannerContext context)
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(context.Manifest);

            var manifest = context.Manifest;
            var current = context.Current;
            var accumulator = new PlanAccumulator();

            PlanBird(context, manifest.Bird ?? new BirdDesiredState(), current, accumulator);
            PlanResources(manifest, current, accumulator);
            AddDestructiveWarnings(manifest, accumulator);

            return new PlanResult
            {
                Changed = accumulator.Operations.Count > 0 || accumulator.BirdConfChanged,
                BaseGeneration = current?.CurrentGeneration ?? 0,
                Operations = accumulator.Operations,
                Warnings = accumulator.Warnings,
                RequiresConfirmation = accumulator.RequiresConfirmation,
                EstimatedBytes = accumulator.EstimatedBytes,
                BlocksChanged = accumulator.BlocksChanged,
                BirdConfChanged = accumulator.BirdConfChanged,
                GeneratedBirdConfHash = accumulator.GeneratedBirdConfHash
            };
        }

        /// <summary>
        /// Performs the plan bird operation.
        /// </summary>
        /// <param name="context">The context.</param>
        /// <param name="desired">The desired.</param>
        /// <param name="current">The current.</param>
        /// <param name="accumulator">The accumulator.</param>
        private static void PlanBird(
            PlannerContext context,
            BirdDesiredState desired,
            StateSnapshot? current,
            PlanAccumulator accumulator)
        {
            var desiredBlocks = IndexById(desired.Blocks, static block => block.Id, "Bird block", accumulator);
            var desiredAssets = IndexById(desired.Assets, static asset => asset.Id, "Bird asset", accumulator);
            var currentBlocks = IndexById(current?.Blocks, static block => block.Id, "current Bird block", accumulator);
            var currentAssets = IndexById(current?.Assets, static asset => asset.Id, "current Bird asset", accumulator);

            var blockOperations = new List<PlanOperation>();
            foreach (var block in desiredBlocks.Values.OrderBy(static block => block.Id, StringComparer.Ordinal))
            {
                if (!currentBlocks.TryGetValue(block.Id, out var existing))
                {
                    blockOperations.Add(new PlanOperation
                    {
                        Kind = PlanOperationKind.BlockAdd,
                        Target = block.Id,
                        Description = $"Add {ScopeLabel(block.Scope)} Bird block '{block.Id}'."
                    });
                }
                else if (!BlocksEquivalent(existing, block))
                {
                    blockOperations.Add(new PlanOperation
                    {
                        Kind = PlanOperationKind.BlockUpdate,
                        Target = block.Id,
                        Description =
                            $"Update {ScopeLabel(block.Scope)} Bird block '{block.Id}' ({string.Join(", ", DescribeBlockChanges(existing, block))})."
                    });
                }
            }

            foreach (var existing in currentBlocks.Values
                         .Where(block => !desiredBlocks.ContainsKey(block.Id))
                         .OrderBy(static block => block.Id, StringComparer.Ordinal))
            {
                blockOperations.Add(new PlanOperation
                {
                    Kind = PlanOperationKind.BlockDelete,
                    Target = existing.Id,
                    Description = $"Delete {ScopeLabel(existing.Scope)} Bird block '{existing.Id}'.",
                    Destructive = true
                });
            }

            var assetOperations = new List<PlanOperation>();
            foreach (var asset in desiredAssets.Values.OrderBy(static asset => asset.Id, StringComparer.Ordinal))
            {
                if (!currentAssets.TryGetValue(asset.Id, out var existing))
                {
                    assetOperations.Add(new PlanOperation
                    {
                        Kind = PlanOperationKind.AssetAdd,
                        Target = asset.Id,
                        Description = $"Add Bird asset '{asset.Id}' ({asset.Path})."
                    });
                }
                else if (!AssetsEquivalent(existing, asset))
                {
                    assetOperations.Add(new PlanOperation
                    {
                        Kind = PlanOperationKind.AssetUpdate,
                        Target = asset.Id,
                        Description = $"Update Bird asset '{asset.Id}' ({asset.Path})."
                    });
                }
            }

            foreach (var existing in currentAssets.Values
                         .Where(asset => !desiredAssets.ContainsKey(asset.Id))
                         .OrderBy(static asset => asset.Id, StringComparer.Ordinal))
            {
                assetOperations.Add(new PlanOperation
                {
                    Kind = PlanOperationKind.AssetDelete,
                    Target = existing.Id,
                    Description = $"Delete Bird asset '{existing.Id}' ({existing.Path}).",
                    Destructive = true
                });
            }

            accumulator.Operations.AddRange(blockOperations);
            accumulator.Operations.AddRange(assetOperations);
            accumulator.BlocksChanged = blockOperations.Count;

            if (context.CurrentDisabledGlobalBlockIds is { } currentDisabled)
            {
                var desiredDisabled = desired.DisabledGlobalBlockIds ?? [];
                if (!DesiredResourceComparer.StringSetsEquivalent(currentDisabled, desiredDisabled))
                {
                    accumulator.BlocksChanged++;
                    accumulator.AddWarning(
                        $"Disabled global Bird block set changed to [{string.Join(", ", desiredDisabled)}].");
                }
            }

            PlanBirdConfiguration(context, desired, desiredBlocks, desiredAssets, current, accumulator);
        }

        /// <summary>
        /// Performs the plan bird configuration operation.
        /// </summary>
        /// <param name="context">The context.</param>
        /// <param name="desired">The desired.</param>
        /// <param name="desiredBlocks">The desired blocks.</param>
        /// <param name="desiredAssets">The desired assets.</param>
        /// <param name="current">The current.</param>
        /// <param name="accumulator">The accumulator.</param>
        private static void PlanBirdConfiguration(
            PlannerContext context,
            BirdDesiredState desired,
            IReadOnlyDictionary<string, BirdBlockDescriptor> desiredBlocks,
            IReadOnlyDictionary<string, BirdAssetDescriptor> desiredAssets,
            StateSnapshot? current,
            PlanAccumulator accumulator)
        {
            var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var cache = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
            var estimatedShas = new HashSet<string>(StringComparer.Ordinal);
            var missing = new List<string>();

            foreach (var block in desiredBlocks.Values.OrderBy(static block => block.Id, StringComparer.Ordinal))
            {
                if (TryResolveBlob(block.Sha256, block.Size, context, cache, out var content, out var problem))
                {
                    blobs[block.Sha256] = content;
                    continue;
                }

                if (estimatedShas.Add(block.Sha256))
                {
                    accumulator.EstimatedBytes += Math.Max(block.Size, 0);
                }

                missing.Add($"Missing blob {ShortHash(block.Sha256)} for Bird block '{block.Id}' ({problem}).");
            }

            foreach (var asset in desiredAssets.Values.OrderBy(static asset => asset.Id, StringComparer.Ordinal))
            {
                if (TryResolveBlob(asset.Sha256, asset.Size, context, cache, out var content, out var problem))
                {
                    blobs[asset.Sha256] = content;
                    continue;
                }

                if (estimatedShas.Add(asset.Sha256))
                {
                    accumulator.EstimatedBytes += Math.Max(asset.Size, 0);
                }

                missing.Add($"Missing blob {ShortHash(asset.Sha256)} for Bird asset '{asset.Id}' ({problem}).");
            }

            foreach (var warning in missing)
            {
                accumulator.AddWarning(warning);
            }

            var currentHash = current?.GeneratedBirdConfHash ?? string.Empty;
            if (desiredBlocks.Count == 0)
            {
                if (currentHash.Length > 0 || (current?.Blocks.Count ?? 0) > 0 || (current?.Assets.Count ?? 0) > 0)
                {
                    accumulator.AddWarning("No Bird blocks are desired; bird.conf will not be regenerated.");
                }

                return;
            }

            if (missing.Count > 0)
            {
                accumulator.BirdConfChanged = true;
                return;
            }

            try
            {
                var generated = BirdConfigGenerator.Generate(
                    context.Manifest.NodeName,
                    context.BirdRoot,
                    context.BirdConfigFile,
                    desiredBlocks.Values.OrderBy(static block => block.Id, StringComparer.Ordinal).ToList(),
                    desired.DisabledGlobalBlockIds ?? [],
                    desiredAssets.Values.OrderBy(static asset => asset.Id, StringComparer.Ordinal).ToList(),
                    blobs);

                accumulator.GeneratedBirdConfHash = generated.BirdConfHash;
                foreach (var warning in generated.Warnings)
                {
                    accumulator.AddWarning(warning);
                }

                accumulator.BirdConfChanged = !string.Equals(
                    generated.BirdConfHash,
                    currentHash,
                    StringComparison.Ordinal);

                if (accumulator.BirdConfChanged)
                {
                    accumulator.Operations.Add(new PlanOperation
                    {
                        Kind = PlanOperationKind.BirdConfUpdate,
                        Target = context.BirdConfigFile,
                        Description = $"Regenerate Bird configuration '{context.BirdConfigFile}'."
                    });
                }
            }
            catch (BirdConfigurationException exception)
            {
                accumulator.AddWarning("Bird configuration is invalid: " + exception.Message);
                accumulator.BirdConfChanged = true;
            }
            catch (ArgumentException exception)
            {
                accumulator.AddWarning("Bird configuration cannot be generated: " + exception.Message);
                accumulator.BirdConfChanged = true;
            }
        }

        /// <summary>
        /// Performs the plan resources operation.
        /// </summary>
        /// <param name="manifest">The manifest.</param>
        /// <param name="current">The current.</param>
        /// <param name="accumulator">The accumulator.</param>
        private static void PlanResources(ApplyManifest manifest, StateSnapshot? current, PlanAccumulator accumulator)
        {
            var desired = manifest.Resources ?? new DesiredResources();
            var applied = current?.Resources ?? new DesiredResources();

            PlanInterfaces(desired.Interfaces, applied.Interfaces, accumulator);
            PlanTunnels(desired.Tunnels, applied.Tunnels, accumulator);
            PlanSecrets(desired.Secrets, applied.Secrets, manifest, accumulator);
        }

        /// <summary>
        /// Performs the plan interfaces operation.
        /// </summary>
        /// <param name="desiredInterfaces">The desired interfaces.</param>
        /// <param name="currentInterfaces">The current interfaces.</param>
        /// <param name="accumulator">The accumulator.</param>
        private static void PlanInterfaces(
            IReadOnlyList<InterfaceDesired>? desiredInterfaces,
            IReadOnlyList<InterfaceDesired>? currentInterfaces,
            PlanAccumulator accumulator)
        {
            var currentById = IndexById(currentInterfaces, static item => item.Id, "current interface", accumulator);
            var desiredById = IndexById(
                FilterAbsent(desiredInterfaces, accumulator, "interface"),
                static item => item.Id,
                "desired interface",
                accumulator);

            foreach (var desired in desiredById.Values.OrderBy(static item => item.Id, StringComparer.Ordinal))
            {
                if (!currentById.TryGetValue(desired.Id, out var existing))
                {
                    accumulator.Operations.Add(new PlanOperation
                    {
                        Kind = PlanOperationKind.InterfaceCreate,
                        Target = desired.Id,
                        Description = $"Create interface '{desired.Name}' ({desired.Kind})."
                    });

                    if (desired.Kind == InterfaceKind.Physical)
                    {
                        accumulator.RequiresConfirmation = true;
                        accumulator.AddWarning(
                            $"Physical interface '{desired.Name}' is being configured; operator confirmation is required.");
                    }

                    continue;
                }

                var changes = DesiredResourceComparer.DescribeInterfaceChanges(existing, desired);
                if (changes.Count == 0)
                {
                    continue;
                }

                accumulator.Operations.Add(new PlanOperation
                {
                    Kind = PlanOperationKind.InterfaceUpdate,
                    Target = desired.Id,
                    Description = $"Update interface '{desired.Name}' ({string.Join(", ", changes)}).",
                    Destructive = desired.DesiredState == DesiredPresence.Down
                });

                if (DesiredResourceComparer.HasPhysicalImpact(existing, desired))
                {
                    accumulator.RequiresConfirmation = true;
                    accumulator.AddWarning(
                        $"Physical interface '{desired.Name}' changes ({string.Join(", ", changes)}) require operator confirmation.");
                }
            }

            foreach (var existing in currentById.Values
                         .Where(item => !desiredById.ContainsKey(item.Id))
                         .OrderBy(static item => item.Id, StringComparer.Ordinal))
            {
                accumulator.Operations.Add(new PlanOperation
                {
                    Kind = PlanOperationKind.InterfaceDelete,
                    Target = existing.Id,
                    Description = $"Delete interface '{existing.Name}' ({existing.Kind}).",
                    Destructive = true
                });

                if (existing.Kind == InterfaceKind.Physical)
                {
                    accumulator.RequiresConfirmation = true;
                    accumulator.AddWarning(
                        $"Physical interface '{existing.Name}' would be deleted; deleting a physical interface requires operator confirmation.");
                }
            }
        }

        /// <summary>
        /// Performs the plan tunnels operation.
        /// </summary>
        /// <param name="desiredTunnels">The desired tunnels.</param>
        /// <param name="currentTunnels">The current tunnels.</param>
        /// <param name="accumulator">The accumulator.</param>
        private static void PlanTunnels(
            IReadOnlyList<TunnelDesired>? desiredTunnels,
            IReadOnlyList<TunnelDesired>? currentTunnels,
            PlanAccumulator accumulator)
        {
            var currentById = IndexById(currentTunnels, static item => item.Id, "current tunnel", accumulator);
            var desiredById = IndexById(
                FilterAbsent(desiredTunnels, accumulator, "tunnel"),
                static item => item.Id,
                "desired tunnel",
                accumulator);

            foreach (var desired in desiredById.Values.OrderBy(static item => item.Id, StringComparer.Ordinal))
            {
                if (!currentById.TryGetValue(desired.Id, out var existing))
                {
                    accumulator.Operations.Add(new PlanOperation
                    {
                        Kind = PlanOperationKind.TunnelCreate,
                        Target = desired.Id,
                        Description = $"Create {desired.Kind} tunnel '{desired.Name}'."
                    });
                    continue;
                }

                var changes = DesiredResourceComparer.DescribeTunnelChanges(existing, desired);
                if (changes.Count == 0)
                {
                    continue;
                }

                accumulator.Operations.Add(new PlanOperation
                {
                    Kind = PlanOperationKind.TunnelUpdate,
                    Target = desired.Id,
                    Description = $"Update {desired.Kind} tunnel '{desired.Name}' ({string.Join(", ", changes)}).",
                    Destructive = desired.DesiredState == DesiredPresence.Down
                });
            }

            foreach (var existing in currentById.Values
                         .Where(item => !desiredById.ContainsKey(item.Id))
                         .OrderBy(static item => item.Id, StringComparer.Ordinal))
            {
                accumulator.Operations.Add(new PlanOperation
                {
                    Kind = PlanOperationKind.TunnelDelete,
                    Target = existing.Id,
                    Description = $"Delete {existing.Kind} tunnel '{existing.Name}'.",
                    Destructive = true
                });
            }
        }

        /// <summary>
        /// Performs the plan secrets operation.
        /// </summary>
        /// <param name="desiredSecrets">The desired secrets.</param>
        /// <param name="currentSecrets">The current secrets.</param>
        /// <param name="manifest">The manifest.</param>
        /// <param name="accumulator">The accumulator.</param>
        private static void PlanSecrets(
            IReadOnlyList<SecretDescriptor>? desiredSecrets,
            IReadOnlyList<SecretDescriptor>? currentSecrets,
            ApplyManifest manifest,
            PlanAccumulator accumulator)
        {
            var currentById = IndexById(currentSecrets, static item => item.Id, "current secret", accumulator);
            var desiredById = IndexById(desiredSecrets, static item => item.Id, "desired secret", accumulator);
            var referenced = CollectTunnelSecretReferences(manifest.Resources?.Tunnels);

            foreach (var desired in desiredById.Values.OrderBy(static item => item.Id, StringComparer.Ordinal))
            {
                if (!currentById.TryGetValue(desired.Id, out var existing))
                {
                    accumulator.Operations.Add(new PlanOperation
                    {
                        Kind = PlanOperationKind.SecretAdd,
                        Target = desired.Id,
                        Description = $"Add secret '{desired.Id}'."
                    });
                }
                else if (!DesiredResourceComparer.AreSecretsEquivalent(existing, desired))
                {
                    accumulator.Operations.Add(new PlanOperation
                    {
                        Kind = PlanOperationKind.SecretUpdate,
                        Target = desired.Id,
                        Description = $"Update secret '{desired.Id}'."
                    });
                }
            }

            foreach (var existing in currentById.Values
                         .Where(item => !desiredById.ContainsKey(item.Id))
                         .OrderBy(static item => item.Id, StringComparer.Ordinal))
            {
                if (referenced.Contains(existing.Id))
                {
                    // Deleting a secret that a desired tunnel still points at would only move the
                    // failure to tunnel apply time, after interfaces were already changed.
                    accumulator.AddWarning(
                        $"Secret '{existing.Id}' is no longer declared but is still referenced by a desired tunnel; the stored value is kept.");
                    continue;
                }

                accumulator.Operations.Add(new PlanOperation
                {
                    Kind = PlanOperationKind.SecretDelete,
                    Target = existing.Id,
                    Description = $"Delete secret '{existing.Id}'.",
                    Destructive = true
                });
            }

            foreach (var id in referenced)
            {
                if (!desiredById.ContainsKey(id) && !currentById.ContainsKey(id))
                {
                    accumulator.AddWarning(
                        $"A tunnel references secret '{id}' which is neither declared in the manifest nor stored on the node.");
                }
            }

            foreach (var pair in manifest.SecretValues ?? [])
            {
                if (!desiredById.TryGetValue(pair.Key, out var descriptor))
                {
                    accumulator.AddWarning(
                        $"A secret value was supplied for undeclared secret '{pair.Key}' and will be ignored.");
                    continue;
                }

                var actual = ContentHash.Sha256Hex(pair.Value ?? string.Empty);
                if (!string.Equals(actual, descriptor.Sha256, StringComparison.Ordinal))
                {
                    accumulator.AddWarning(
                        $"Secret value for '{pair.Key}' does not match the declared SHA-256.");
                }
            }
        }

        /// <summary>
        /// WireGuard private key and preshared key references declared by the desired tunnels.
        /// </summary>
        private static HashSet<string> CollectTunnelSecretReferences(IReadOnlyList<TunnelDesired>? tunnels)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (tunnels is null)
            {
                return ids;
            }

            foreach (var tunnel in tunnels)
            {
                var settings = tunnel.WireGuard;
                if (settings is null)
                {
                    continue;
                }

                if (settings.PrivateKeyRef is { Length: > 0 } privateKeyRef)
                {
                    ids.Add(privateKeyRef);
                }

                foreach (var peer in settings.Peers)
                {
                    if (peer.PresharedKeyRef is { Length: > 0 } presharedKeyRef)
                    {
                        ids.Add(presharedKeyRef);
                    }
                }
            }

            return ids;
        }

        /// <summary>
        /// Filters the absent.
        /// </summary>
        /// <param name="interfaces">The interfaces.</param>
        /// <param name="accumulator">The accumulator.</param>
        /// <param name="label">The label.</param>
        /// <returns>The resulting collection.</returns>
        private static IEnumerable<InterfaceDesired> FilterAbsent(
            IReadOnlyList<InterfaceDesired>? interfaces,
            PlanAccumulator accumulator,
            string label)
        {
            foreach (var item in interfaces ?? [])
            {
                if (item.DesiredState == DesiredPresence.Absent)
                {
                    accumulator.AddWarning($"Desired {label} '{item.Id}' is declared absent and will be removed.");
                    continue;
                }

                yield return item;
            }
        }

        /// <summary>
        /// Filters the absent.
        /// </summary>
        /// <param name="tunnels">The tunnels.</param>
        /// <param name="accumulator">The accumulator.</param>
        /// <param name="label">The label.</param>
        /// <returns>The resulting collection.</returns>
        private static IEnumerable<TunnelDesired> FilterAbsent(
            IReadOnlyList<TunnelDesired>? tunnels,
            PlanAccumulator accumulator,
            string label)
        {
            foreach (var item in tunnels ?? [])
            {
                if (item.DesiredState == DesiredPresence.Absent)
                {
                    accumulator.AddWarning($"Desired {label} '{item.Id}' is declared absent and will be removed.");
                    continue;
                }

                yield return item;
            }
        }

        /// <summary>
        /// Performs the index by id operation.
        /// </summary>
        /// <param name="items">The items.</param>
        /// <param name="idSelector">The id selector.</param>
        /// <param name="label">The label.</param>
        /// <param name="accumulator">The accumulator.</param>
        private static Dictionary<string, T> IndexById<T>(
            IEnumerable<T>? items,
            Func<T, string> idSelector,
            string label,
            PlanAccumulator accumulator)
        {
            var result = new Dictionary<string, T>(StringComparer.Ordinal);
            foreach (var item in items ?? [])
            {
                var id = idSelector(item) ?? string.Empty;
                if (!result.TryAdd(id, item))
                {
                    accumulator.AddWarning($"Duplicate {label} id '{id}' was ignored.");
                }
            }

            return result;
        }

        /// <summary>
        /// Performs the blocks equivalent operation.
        /// </summary>
        /// <param name="left">The left.</param>
        /// <param name="right">The right.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        private static bool BlocksEquivalent(BirdBlockDescriptor left, BirdBlockDescriptor right)
        {
            return string.Equals(left.Id, right.Id, StringComparison.Ordinal) &&
                   left.Scope == right.Scope &&
                   left.Kind == right.Kind &&
                   left.Order == right.Order &&
                   left.Enabled == right.Enabled &&
                   string.Equals(left.ReplacesGlobalBlockId, right.ReplacesGlobalBlockId, StringComparison.Ordinal) &&
                   string.Equals(left.Sha256, right.Sha256, StringComparison.Ordinal) &&
                   left.Size == right.Size;
        }

        /// <summary>
        /// Performs the describe block changes operation.
        /// </summary>
        /// <param name="current">The current.</param>
        /// <param name="desired">The desired.</param>
        /// <returns>The resulting collection.</returns>
        private static List<string> DescribeBlockChanges(BirdBlockDescriptor current, BirdBlockDescriptor desired)
        {
            var changes = new List<string>();
            if (current.Kind != desired.Kind)
            {
                changes.Add("kind");
            }

            if (current.Order != desired.Order)
            {
                changes.Add(
                    $"order {current.Order.ToString(CultureInfo.InvariantCulture)} -> {desired.Order.ToString(CultureInfo.InvariantCulture)}");
            }

            if (current.Enabled != desired.Enabled)
            {
                changes.Add(desired.Enabled ? "enabled" : "disabled");
            }

            if (!string.Equals(current.ReplacesGlobalBlockId, desired.ReplacesGlobalBlockId, StringComparison.Ordinal))
            {
                changes.Add("replacement target");
            }

            if (!string.Equals(current.Sha256, desired.Sha256, StringComparison.Ordinal) || current.Size != desired.Size)
            {
                changes.Add("content");
            }

            if (changes.Count == 0)
            {
                changes.Add("scope");
            }

            return changes;
        }

        /// <summary>
        /// Performs the assets equivalent operation.
        /// </summary>
        /// <param name="left">The left.</param>
        /// <param name="right">The right.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        private static bool AssetsEquivalent(BirdAssetDescriptor left, BirdAssetDescriptor right)
        {
            return string.Equals(left.Id, right.Id, StringComparison.Ordinal) &&
                   string.Equals(left.Path, right.Path, StringComparison.Ordinal) &&
                   string.Equals(left.Sha256, right.Sha256, StringComparison.Ordinal) &&
                   left.Size == right.Size;
        }

        /// <summary>
        /// Attempts to resolve blob.
        /// </summary>
        /// <param name="sha256">The sha256.</param>
        /// <param name="expectedSize">The expected size.</param>
        /// <param name="context">The context.</param>
        /// <param name="cache">The cache.</param>
        /// <param name="content">The content.</param>
        /// <param name="problem">The problem.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        private static bool TryResolveBlob(
            string sha256,
            long expectedSize,
            PlannerContext context,
            Dictionary<string, byte[]?> cache,
            out byte[] content,
            out string problem)
        {
            content = [];
            problem = string.Empty;
            var hash = sha256 ?? string.Empty;

            if (!ContentHash.IsValidSha256Hex(hash))
            {
                problem = "invalid SHA-256";
                return false;
            }

            if (!cache.TryGetValue(hash, out var candidate))
            {
                candidate = null;
                if (context.Manifest.Blobs is { } blobs && blobs.TryGetValue(hash, out var embedded))
                {
                    candidate = embedded;
                }
                else if (context.BlobResolver is { } resolver)
                {
                    candidate = resolver(hash);
                }

                cache[hash] = candidate;
            }

            if (candidate is null)
            {
                problem = "content is not available locally";
                return false;
            }

            if (candidate.LongLength != expectedSize)
            {
                problem = string.Concat(
                    "size mismatch, declared ",
                    expectedSize.ToString(CultureInfo.InvariantCulture),
                    " bytes but content is ",
                    candidate.LongLength.ToString(CultureInfo.InvariantCulture));
                cache[hash] = null;
                return false;
            }

            var actual = ContentHash.Sha256Hex(candidate);
            if (!string.Equals(actual, hash, StringComparison.Ordinal))
            {
                problem = "hash mismatch";
                cache[hash] = null;
                return false;
            }

            content = candidate;
            return true;
        }

        /// <summary>
        /// Performs the short hash operation.
        /// </summary>
        /// <param name="sha256">The sha256.</param>
        /// <returns>The resulting string.</returns>
        private static string ShortHash(string sha256)
        {
            if (string.IsNullOrEmpty(sha256))
            {
                return "<none>";
            }

            return sha256.Length <= 12 ? sha256 : sha256[..12];
        }

        /// <summary>
        /// Performs the scope label operation.
        /// </summary>
        /// <param name="scope">The scope.</param>
        /// <returns>The resulting string.</returns>
        private static string ScopeLabel(BirdBlockScope scope)
        {
            return scope == BirdBlockScope.Global ? "global" : "node";
        }

        /// <summary>
        /// Adds the destructive warnings.
        /// </summary>
        /// <param name="manifest">The manifest.</param>
        /// <param name="accumulator">The accumulator.</param>
        private static void AddDestructiveWarnings(ApplyManifest manifest, PlanAccumulator accumulator)
        {
            var destructive = accumulator.Operations
                .Where(static operation => operation.Destructive)
                .ToList();

            if (destructive.Count == 0)
            {
                return;
            }

            foreach (var operation in destructive)
            {
                accumulator.AddWarning($"Destructive operation: {operation.Description}");
            }

            if (manifest.Options?.AllowDangerous != true)
            {
                accumulator.AddWarning(
                    $"{destructive.Count.ToString(CultureInfo.InvariantCulture)} destructive operation(s) are planned while AllowDangerous is not set.");
            }
        }

        /// <summary>
        /// Represents the Plan accumulator.
        /// </summary>
        private sealed class PlanAccumulator
        {
            /// <summary>
            /// Stores the set of already recorded warning messages.
            /// </summary>
            private readonly HashSet<string> _warningSet = new(StringComparer.Ordinal);

            /// <summary>
            /// Gets the planned operations.
            /// </summary>
            public List<PlanOperation> Operations { get; } = [];

            /// <summary>
            /// Gets the accumulated warnings.
            /// </summary>
            public List<string> Warnings { get; } = [];

            /// <summary>
            /// Gets or sets a value indicating whether operator confirmation is required.
            /// </summary>
            public bool RequiresConfirmation { get; set; }

            /// <summary>
            /// Gets or sets the estimated number of bytes to write.
            /// </summary>
            public long EstimatedBytes { get; set; }

            /// <summary>
            /// Gets or sets the number of changed Bird blocks.
            /// </summary>
            public int BlocksChanged { get; set; }

            /// <summary>
            /// Gets or sets a value indicating whether bird.conf changed.
            /// </summary>
            public bool BirdConfChanged { get; set; }

            /// <summary>
            /// Gets or sets the generated bird.conf hash.
            /// </summary>
            public string GeneratedBirdConfHash { get; set; } = string.Empty;

            public void AddWarning(string warning)
            {
                if (!string.IsNullOrWhiteSpace(warning) && _warningSet.Add(warning))
                {
                    Warnings.Add(warning);
                }
            }
        }
    }
}
