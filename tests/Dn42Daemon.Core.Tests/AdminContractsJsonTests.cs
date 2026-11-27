using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using System.Text.Json;
using Xunit;

namespace Dn42Daemon.Core.Tests;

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

    /// <summary>Round-trips the SSH API node identity, role and version.</summary>
    [Fact]
    public void DaemonInfoRoundTrips()
    {
        var info = new DaemonInfoResponse
        {
            NodeName = "cn1",
            DaemonVersion = "test",
            ProtocolVersion = SshApiProtocol.Version,
            Actor = "ssh:dev",
            Role = TrustRole.Admin
        };
        var encoded = JsonSerializer.Serialize(info, Dn42JsonContext.Default.DaemonInfoResponse);
        var decoded = JsonSerializer.Deserialize(encoded, Dn42JsonContext.Default.DaemonInfoResponse);

        Assert.NotNull(decoded);
        Assert.Equal("ssh:dev", decoded.Actor);
        Assert.Equal(TrustRole.Admin, decoded.Role);
        Assert.Equal(2, decoded.ProtocolVersion);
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
