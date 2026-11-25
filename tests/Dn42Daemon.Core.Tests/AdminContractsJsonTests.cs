using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using System.Text.Json;
using Xunit;

namespace Dn42Daemon.Core.Tests
{
    /// <summary>
    /// Round-trips the admin contracts through the source-generated context. The daemon is AOT
    /// published with reflection-based serialization disabled, so a missing
    /// <c>[JsonSerializable]</c> entry only fails at runtime; these tests catch it at build time.
    /// </summary>
    public sealed class AdminContractsJsonTests
    {
        /// <summary>
        /// Generations and detail round trip.
        /// </summary>
        [Fact]
        public void GenerationsAndDetailRoundTrip()
        {
            var response = new GenerationsResponse
            {
                Generations =
                [
                    new GenerationSummary
                    {
                        Generation = 7,
                        GenerationId = "gen-7",
                        CreatedAt = DateTimeOffset.UnixEpoch,
                        Actor = "pgp:ABCD",
                        BirdConfHash = new string('a', 64),
                        BlockCount = 3,
                        AssetCount = 1
                    }
                ]
            };

            var json = JsonSerializer.Serialize(response, Dn42JsonContext.Default.GenerationsResponse);
            var parsed = JsonSerializer.Deserialize(json, Dn42JsonContext.Default.GenerationsResponse);

            Assert.NotNull(parsed);
            var summary = Assert.Single(parsed.Generations);
            Assert.Equal(7, summary.Generation);
            Assert.Equal("gen-7", summary.GenerationId);
            Assert.Equal(3, summary.BlockCount);

            var request = new GenerationRequest { Generation = 7 };
            var requestJson = JsonSerializer.Serialize(request, Dn42JsonContext.Default.GenerationRequest);
            Assert.Contains("\"generation\":7", requestJson, StringComparison.Ordinal);
        }

        /// <summary>
        /// Reconcile diagnostics and config round trip.
        /// </summary>
        [Fact]
        public void ReconcileDiagnosticsAndConfigRoundTrip()
        {
            var reconcile = new ReconcileResponse
            {
                Changed = true,
                ReconciledAt = DateTimeOffset.UnixEpoch,
                State = new StateSnapshot
                {
                    NodeName = "cn1",
                    CurrentGeneration = 2,
                    CurrentGenerationId = "gen-2"
                }
            };
            var reconcileJson = JsonSerializer.Serialize(reconcile, Dn42JsonContext.Default.ReconcileResponse);
            var reconcileParsed = JsonSerializer.Deserialize(reconcileJson, Dn42JsonContext.Default.ReconcileResponse);
            Assert.NotNull(reconcileParsed);
            Assert.True(reconcileParsed.Changed);
            Assert.Equal("cn1", reconcileParsed.State?.NodeName);

            var diagnostics = new DiagnosticsResponse
            {
                DaemonVersion = "0.2.0",
                GeneratedAt = DateTimeOffset.UnixEpoch,
                Checks =
                [
                    new DiagnosticCheck
                    {
                        Id = "storage.root",
                        Label = "存储根目录",
                        Status = DiagnosticStatus.Error,
                        Detail = "目录不存在",
                        Remedy = "创建目录"
                    }
                ]
            };
            var diagnosticsJson = JsonSerializer.Serialize(diagnostics, Dn42JsonContext.Default.DiagnosticsResponse);
            var diagnosticsParsed = JsonSerializer.Deserialize(diagnosticsJson, Dn42JsonContext.Default.DiagnosticsResponse);
            var check = Assert.Single(diagnosticsParsed!.Checks);
            Assert.Equal(DiagnosticStatus.Error, check.Status);

            var config = new DaemonConfigView
            {
                NodeName = "cn1",
                Listen = ["http://127.0.0.1:8787"],
                AllowedCidrs = ["127.0.0.1/32"],
                NetworkBackend = "ifupdown",
                AuditAnchorEnabled = true,
                AuditAnchorEndpoint = "https://anchor.example/"
            };
            var configJson = JsonSerializer.Serialize(config, Dn42JsonContext.Default.DaemonConfigView);
            var configParsed = JsonSerializer.Deserialize(configJson, Dn42JsonContext.Default.DaemonConfigView);
            Assert.Equal("ifupdown", configParsed!.NetworkBackend);
            Assert.True(configParsed.AuditAnchorEnabled);
            Assert.NotNull(configParsed.AuditAnchorEndpoint);
        }

        /// <summary>
        /// Trust contracts round trip.
        /// </summary>
        [Fact]
        public void TrustContractsRoundTrip()
        {
            var entry = new TrustEntry
            {
                Name = "dev",
                Method = AuthenticationMethod.OpenPgp,
                Identity = "pgp:0123456789ABCDEF0123456789ABCDEF01234567",
                Role = TrustRole.Admin,
                Fingerprint = "0123456789ABCDEF0123456789ABCDEF01234567",
                AddedAt = DateTimeOffset.UnixEpoch
            };

            var list = new TrustListResponse { Entries = [entry], Version = "v1" };
            var listJson = JsonSerializer.Serialize(list, Dn42JsonContext.Default.TrustListResponse);
            var listParsed = JsonSerializer.Deserialize(listJson, Dn42JsonContext.Default.TrustListResponse);
            var parsedEntry = Assert.Single(listParsed!.Entries);
            Assert.Equal(TrustRole.Admin, parsedEntry.Role);
            Assert.Equal("v1", listParsed.Version);

            var add = new TrustAddRequest
            {
                Method = "pgp",
                Name = "dev",
                Role = "admin",
                PublicKeyArmored = "-----BEGIN PGP PUBLIC KEY BLOCK-----"
            };
            var addJson = JsonSerializer.Serialize(add, Dn42JsonContext.Default.TrustAddRequest);
            Assert.Contains("\"role\":\"admin\"", addJson, StringComparison.Ordinal);

            var mutation = new TrustMutationResponse { Success = true, Version = "v2", Entry = entry };
            var mutationJson = JsonSerializer.Serialize(mutation, Dn42JsonContext.Default.TrustMutationResponse);
            var mutationParsed = JsonSerializer.Deserialize(mutationJson, Dn42JsonContext.Default.TrustMutationResponse);
            Assert.True(mutationParsed!.Success);
            Assert.Equal("v2", mutationParsed.Version);

            var remove = new TrustRemoveRequest { Identity = entry.Identity, Method = "pgp" };
            var removeJson = JsonSerializer.Serialize(remove, Dn42JsonContext.Default.TrustRemoveRequest);
            Assert.Contains("pgp", removeJson, StringComparison.Ordinal);
        }

        /// <summary>
        /// Empty request round trips.
        /// </summary>
        [Fact]
        public void EmptyRequestRoundTrips()
        {
            var json = JsonSerializer.Serialize(new EmptyRequest(), Dn42JsonContext.Default.EmptyRequest);
            Assert.Equal("{}", json);
            Assert.NotNull(JsonSerializer.Deserialize(json, Dn42JsonContext.Default.EmptyRequest));
        }
    }
}
