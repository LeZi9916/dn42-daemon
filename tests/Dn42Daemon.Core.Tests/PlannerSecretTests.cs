using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Planning;
using Xunit;

namespace Dn42Daemon.Core.Tests
{
    public sealed class PlannerSecretTests
    {
        private const string SecretId = "wg0-key";

        [Fact]
        public void UnreferencedSecretIsPlannedForDeletion()
        {
            var current = PlannerTestData.State(
                resources: new DesiredResources
                {
                    Secrets = [Secret("secret-value")]
                });
            var manifest = PlannerTestData.Manifest(resources: new DesiredResources());

            var result = DesiredStatePlanner.Plan(current, manifest);

            var operation = Assert.Single(result.Operations);
            Assert.Equal(PlanOperationKind.SecretDelete, operation.Kind);
            Assert.Equal(SecretId, operation.Target);
            Assert.True(operation.Destructive);
        }

        [Fact]
        public void ReferencedSecretIsKeptWhenTheManifestStopsDeclaringIt()
        {
            var current = PlannerTestData.State(
                resources: new DesiredResources
                {
                    Secrets = [Secret("secret-value")]
                });
            var manifest = PlannerTestData.Manifest(
                resources: new DesiredResources
                {
                    Tunnels = [Tunnel(SecretId)]
                });

            var result = DesiredStatePlanner.Plan(current, manifest);

            Assert.DoesNotContain(result.Operations, static op => op.Kind == PlanOperationKind.SecretDelete);
            Assert.Contains(result.Warnings, static warning => warning.Contains("still referenced", StringComparison.Ordinal));
        }

        [Fact]
        public void DeclaredSecretWithMatchingValueIsSilent()
        {
            const string value = "c2VjcmV0LXZhbHVl";
            var current = PlannerTestData.State(
                resources: new DesiredResources
                {
                    Secrets = [Secret(value)]
                });
            var manifest = PlannerTestData.Manifest(
                resources: new DesiredResources
                {
                    Secrets = [Secret(value)],
                    Tunnels = [Tunnel(SecretId)]
                },
                secretValues: new Dictionary<string, string>(StringComparer.Ordinal) { [SecretId] = value });

            var result = DesiredStatePlanner.Plan(current, manifest);

            Assert.DoesNotContain(
                result.Operations,
                static op => op.Kind is PlanOperationKind.SecretAdd or PlanOperationKind.SecretUpdate or PlanOperationKind.SecretDelete);
            Assert.Empty(result.Warnings);
        }

        [Fact]
        public void SecretValueThatDoesNotMatchTheDescriptorWarns()
        {
            var current = PlannerTestData.State(
                resources: new DesiredResources { Secrets = [Secret("stored-value")] });
            var manifest = PlannerTestData.Manifest(
                resources: new DesiredResources
                {
                    Secrets = [Secret("declared-value")],
                    Tunnels = [Tunnel(SecretId)]
                },
                secretValues: new Dictionary<string, string>(StringComparer.Ordinal) { [SecretId] = "other-value" });

            var result = DesiredStatePlanner.Plan(current, manifest);

            Assert.Contains(result.Warnings, static warning => warning.Contains("does not match the declared SHA-256", StringComparison.Ordinal));
        }

        [Fact]
        public void TunnelReferencingAnUnknownSecretWarns()
        {
            var manifest = PlannerTestData.Manifest(
                resources: new DesiredResources
                {
                    Tunnels = [Tunnel("missing-key")]
                });

            var result = DesiredStatePlanner.Plan(null, manifest);

            Assert.Contains(
                result.Warnings,
                static warning => warning.Contains("neither declared in the manifest nor stored", StringComparison.Ordinal));
        }

        private static SecretDescriptor Secret(string value)
        {
            return new SecretDescriptor
            {
                Id = SecretId,
                Label = SecretId,
                Sha256 = ContentHash.Sha256Hex(value)
            };
        }

        private static TunnelDesired Tunnel(string privateKeyRef)
        {
            return new TunnelDesired
            {
                Id = "wg0",
                Name = "wg0",
                Kind = TunnelKind.WireGuard,
                DesiredState = DesiredPresence.Up,
                Addresses = ["172.20.0.2/32"],
                WireGuard = new WireGuardSettings
                {
                    ListenPort = 51820,
                    PrivateKeyRef = privateKeyRef,
                    Peers = []
                }
            };
        }
    }
}
