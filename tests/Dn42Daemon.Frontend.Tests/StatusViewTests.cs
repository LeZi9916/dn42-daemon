using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.Views;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>Exercises the runtime status page through its compiled Avalonia bindings.</summary>
public sealed class StatusViewTests
{
    /// <summary>Shows snapshot freshness and BGP data, then queries IPv6 through the route form.</summary>
    /// <returns>A task that completes after checking both tabs.</returns>
    [AvaloniaFact]
    public async Task ShowsLookingGlassDataAndSubmitsAnIpv6Query()
    {
        using var session = new FrontendTestSession();
        var sampledAt = new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.Zero);
        session.Connection.StatusMetadata = (sampledAt, false);
        session.Connection.ProtocolMetadata = (sampledAt.AddSeconds(15), true);
        session.Connection.Protocols.Add(new BirdProtocolRow
        {
            Name = "peer_v6",
            Proto = "BGP",
            NeighborAddress = "fe80::1%wg_peer",
            NeighborAsn = 4242421234,
            BgpState = "OpenConfirm"
        });
        session.Connection.Routes = new BirdRoutesResponse { Routes = [new BirdRouteRow { Prefix = "fd00::/48" }] };

        var view = new StatusView { DataContext = session.Status };
        var window = new Window { Width = 1000, Height = 760, Content = view };
        window.Show();
        try
        {
            await session.Status.RefreshCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("2026-11-27 10:00:00 UTC", view.FindControl<TextBlock>("BirdSampledAtText")!.Text);
            Assert.Equal("有效", view.FindControl<TextBlock>("BirdFreshnessText")!.Text);

            var tabs = view.FindControl<TabControl>("StatusTabs")!;
            tabs.SelectedItem = view.FindControl<TabItem>("BirdProtocolsTab");
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.Equal("2026-11-27 10:00:15 UTC", view.FindControl<TextBlock>("ProtocolSampledAtText")!.Text);
            Assert.Contains("已过时", view.FindControl<TextBlock>("ProtocolFreshnessText")!.Text, StringComparison.Ordinal);
            var text = view.GetVisualDescendants().OfType<TextBlock>().Select(static block => block.Text).ToList();
            Assert.Contains("fe80::1%wg_peer", text);
            Assert.Contains("AS4242421234", text);
            Assert.Contains("OpenConfirm", text);

            tabs.SelectedItem = view.FindControl<TabItem>("BirdRoutesTab");
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var prefixInput = view.FindControl<TextBox>("RoutePrefixInput")!;
            var tableInput = view.FindControl<TextBox>("RouteTableInput")!;
            prefixInput.Text = "fd00::/48";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("master6", tableInput.PlaceholderText);

            var query = view.FindControl<Button>("QueryRoutesButton")!;
            var command = Assert.IsAssignableFrom<IAsyncRelayCommand>(query.Command);
            await command.ExecuteAsync(query.CommandParameter);
            Assert.Equal("master6", session.Connection.LastBirdRoutesRequest!.Table);
            Assert.Equal("fd00::/48", Assert.Single(session.Status.Routes).Prefix);
        }
        finally
        {
            window.Close();
        }
    }
}
