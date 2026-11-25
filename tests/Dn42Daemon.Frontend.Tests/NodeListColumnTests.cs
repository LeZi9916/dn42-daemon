using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Contains unit tests for node list column.
    /// </summary>
    public sealed class NodeListColumnTests
    {
        /// <summary>
        /// Endpoint label describes direct tunnel and missing connections.
        /// </summary>
        [Fact]
        public void EndpointLabelDescribesDirectTunnelAndMissingConnections()
        {
            var direct = CreateNode(new NodeConfiguration
            {
                Name = "direct",
                Connection = new NodeConnectionSettings
                {
                    BaseUrl = "http://10.0.0.2:8787/"
                }
            });
            Assert.Equal("http://10.0.0.2:8787/", direct.EndpointLabel);

            var tunnel = CreateNode(new NodeConfiguration
            {
                Name = "tunnel",
                Connection = new NodeConnectionSettings
                {
                    UseSshTunnel = true,
                    SshHost = "vps.example.com",
                    SshUser = "dn42",
                    SshPort = 2222,
                    RemotePort = 8787
                }
            });
            Assert.Equal("dn42@vps.example.com:2222 → 127.0.0.1:8787", tunnel.EndpointLabel);

            var none = CreateNode(new NodeConfiguration { Name = "none" });
            Assert.Equal(NodeEndpoint.NotConfigured, none.EndpointLabel);
        }

        /// <summary>
        /// Endpoint falls back to the legacy connection profile.
        /// </summary>
        [Fact]
        public void EndpointFallsBackToTheLegacyConnectionProfile()
        {
            using var session = new FrontendTestSession();
            var nodeName = session.Fleet.Nodes
                .First(node => session.Service.Snapshot!.Nodes[node.Name].Connection is null)
                .Name;

            session.ProfileStore.SaveProfile(new ConnectionProfileModel
            {
                NodeName = nodeName,
                BaseUrl = "http://198.51.100.20:8787/"
            });
            session.Fleet.Load(session.Service.Snapshot);

            var node = session.Fleet.Nodes.Single(candidate => candidate.Name == nodeName);
            Assert.Equal("http://198.51.100.20:8787/", node.EndpointLabel);
        }

        /// <summary>
        /// Custom column renders node variables and falls back on missing variable.
        /// </summary>
        [Fact]
        public void CustomColumnRendersNodeVariablesAndFallsBackOnMissingVariable()
        {
            using var session = new FrontendTestSession();
            session.Fleet.Load(session.Service.Snapshot);
            var node = session.Service.Snapshot!.Nodes[session.Fleet.SelectedNode!.Name];

            session.Fleet.AddCustomColumnCommand.Execute(null);
            var column = session.Fleet.CustomColumns.Single();
            column.Header = "节点地址";
            column.Template = "{{OWNIP}}";
            session.Fleet.SelectedNode!.ApplyColumns(session.Fleet.VisibleColumns.ToList());

            var cell = session.Fleet.SelectedNode.Cells.Last();
            Assert.Equal(node.Identity.OwnIpv4, cell.Text);

            column.Template = "{{MISSING_VAR}}";
            session.Fleet.SelectedNode.ApplyColumns(session.Fleet.VisibleColumns.ToList());
            cell = session.Fleet.SelectedNode.Cells.Last();
            Assert.Equal("—", cell.Text);
            Assert.Contains("未定义", cell.ToolTip, StringComparison.Ordinal);
        }

        /// <summary>
        /// Column visibility keeps header and cells in sync.
        /// </summary>
        [Fact]
        public void ColumnVisibilityKeepsHeaderAndCellsInSync()
        {
            using var session = new FrontendTestSession();
            session.Fleet.Load(session.Service.Snapshot);
            var node = session.Fleet.SelectedNode!;

            var ipv6 = session.Fleet.Columns.Single(
                column => string.Equals(column.Id, NodeListColumnViewModel.Ipv6ColumnId, StringComparison.Ordinal));
            Assert.False(ipv6.IsVisible);

            ipv6.IsVisible = true;
            Assert.True(ipv6.IsVisible);
            Assert.Contains(ipv6, session.Fleet.VisibleColumns);
            Assert.Equal(session.Fleet.VisibleColumns.Count, node.Cells.Count);

            var asn = session.Fleet.Columns.Single(
                column => string.Equals(column.Id, NodeListColumnViewModel.AsnColumnId, StringComparison.Ordinal));
            asn.IsVisible = false;
            Assert.DoesNotContain(asn, session.Fleet.VisibleColumns);
            Assert.Equal(session.Fleet.VisibleColumns.Count, node.Cells.Count);
        }

        /// <summary>
        /// Column layout is written back to settings and can be reset.
        /// </summary>
        [Fact]
        public void ColumnLayoutIsWrittenBackToSettingsAndCanBeReset()
        {
            using var session = new FrontendTestSession();
            var ipv6 = session.Fleet.Columns.Single(
                column => string.Equals(column.Id, NodeListColumnViewModel.Ipv6ColumnId, StringComparison.Ordinal));
            ipv6.IsVisible = true;

            Assert.Contains(
                session.Settings.NodeListColumns,
                setting => setting.Id == NodeListColumnViewModel.Ipv6ColumnId && setting.IsVisible);

            session.Fleet.AddCustomColumnCommand.Execute(null);
            Assert.Single(session.Fleet.CustomColumns);
            Assert.True(session.Fleet.CanAddCustomColumn);
            Assert.Contains(
                session.Settings.NodeListColumns,
                setting => setting.Id.StartsWith(NodeListColumnSetting.CustomIdPrefix, StringComparison.Ordinal));

            session.Fleet.ResetColumnsCommand.Execute(null);
            Assert.Empty(session.Fleet.CustomColumns);
            Assert.DoesNotContain(
                session.Settings.NodeListColumns,
                setting => setting.Id.StartsWith(NodeListColumnSetting.CustomIdPrefix, StringComparison.Ordinal));
        }

        /// <summary>
        /// Custom column can be removed through its own command.
        /// </summary>
        [Fact]
        public void CustomColumnCanBeRemovedThroughItsOwnCommand()
        {
            using var session = new FrontendTestSession();
            session.Fleet.AddCustomColumnCommand.Execute(null);
            var column = session.Fleet.CustomColumns.Single();

            column.RemoveCommand.Execute(null);

            Assert.Empty(session.Fleet.CustomColumns);
            Assert.DoesNotContain(column, session.Fleet.Columns);
            Assert.DoesNotContain(
                session.Settings.NodeListColumns,
                setting => string.Equals(setting.Id, column.Id, StringComparison.Ordinal));
        }

        /// <summary>
        /// Custom column template validation rejects broken placeholders.
        /// </summary>
        [Fact]
        public void CustomColumnTemplateValidationRejectsBrokenPlaceholders()
        {
            Assert.False(string.IsNullOrEmpty(NodeListColumnViewModel.ValidateTemplate("{{OWNIP")));
            Assert.False(string.IsNullOrEmpty(NodeListColumnViewModel.ValidateTemplate("OWNIP}}")));
            Assert.False(string.IsNullOrEmpty(NodeListColumnViewModel.ValidateTemplate("{{1BAD}}")));
            Assert.Equal(string.Empty, NodeListColumnViewModel.ValidateTemplate("{{OWNIP}} / {{NODE_ID}}"));
            Assert.Equal(string.Empty, NodeListColumnViewModel.ValidateTemplate("静态文本"));
        }

        /// <summary>
        /// Column width is clamped and shared with cells and settings.
        /// </summary>
        [Fact]
        public void ColumnWidthIsClampedAndSharedWithCellsAndSettings()
        {
            using var session = new FrontendTestSession();
            session.Fleet.Load(session.Service.Snapshot);
            var node = session.Fleet.SelectedNode!;
            var ipv4 = session.Fleet.Columns.Single(
                column => string.Equals(column.Id, NodeListColumnViewModel.Ipv4ColumnId, StringComparison.Ordinal));

            ipv4.SetWidth(180);

            Assert.Equal(180, ipv4.Width);
            var cell = node.Cells.Single(candidate => ReferenceEquals(candidate.Column, ipv4));
            Assert.Equal(180, cell.Width);
            Assert.Equal(
                180,
                session.Settings.NodeListColumns.Single(
                    setting => setting.Id == NodeListColumnViewModel.Ipv4ColumnId).Width);

            ipv4.SetWidth(10);
            Assert.Equal(NodeListColumnSetting.MinWidth, ipv4.Width);
            ipv4.SetWidth(10_000);
            Assert.Equal(NodeListColumnSetting.MaxWidth, ipv4.Width);
        }

        /// <summary>
        /// Width text accepts numbers and ignores garbage.
        /// </summary>
        [Fact]
        public void WidthTextAcceptsNumbersAndIgnoresGarbage()
        {
            var column = NodeListColumnViewModel.CreateCustom(1);

            column.WidthText = "240";
            Assert.Equal(240, column.Width);
            Assert.Equal("240", column.WidthText);

            column.WidthText = "not-a-number";
            Assert.Equal(240, column.Width);
            Assert.Equal("240", column.WidthText);
        }

        /// <summary>
        /// Table content width includes name columns actions and padding.
        /// </summary>
        [Fact]
        public void TableContentWidthIncludesNameColumnsActionsAndPadding()
        {
            using var session = new FrontendTestSession();
            session.Fleet.Load(session.Service.Snapshot);
            session.Fleet.SetNameColumnWidth(200);

            var expected = Math.Ceiling(
                session.Fleet.NameColumnWidth
                + session.Fleet.VisibleColumns.Sum(static column => column.Width)
                + NodeListColumnViewModel.ActionsColumnWidth
                + 32);

            Assert.Equal(expected, session.Fleet.TableContentWidth);

            var ipv4 = session.Fleet.Columns.Single(
                column => string.Equals(column.Id, NodeListColumnViewModel.Ipv4ColumnId, StringComparison.Ordinal));
            var before = session.Fleet.TableContentWidth;
            ipv4.SetWidth(ipv4.Width + 40);
            Assert.Equal(before + 40, session.Fleet.TableContentWidth);
        }

        /// <summary>
        /// Name column width is clamped persisted and pushed to rows.
        /// </summary>
        [Fact]
        public void NameColumnWidthIsClampedPersistedAndPushedToRows()
        {
            using var session = new FrontendTestSession();
            session.Fleet.Load(session.Service.Snapshot);

            session.Fleet.SetNameColumnWidth(260);
            Assert.Equal(260, session.Fleet.NameColumnWidth);
            Assert.Equal(260, session.Settings.NodeListNameColumnWidth);
            Assert.All(session.Fleet.Nodes, node => Assert.Equal(260, node.NameColumnWidth));

            session.Fleet.SetNameColumnWidth(10);
            Assert.Equal(NodeListColumnViewModel.MinNameColumnWidth, session.Fleet.NameColumnWidth);
            session.Fleet.SetNameColumnWidth(99_999);
            Assert.Equal(NodeListColumnViewModel.MaxNameColumnWidth, session.Fleet.NameColumnWidth);
        }

        /// <summary>
        /// Narrow viewport collapses detail panel and reports overflow.
        /// </summary>
        [Fact]
        public void NarrowViewportCollapsesDetailPanelAndReportsOverflow()
        {
            using var session = new FrontendTestSession();
            session.Fleet.Load(session.Service.Snapshot);
            Assert.True(session.Fleet.IsDetailVisible);

            session.Fleet.UpdateViewport(900);
            Assert.False(session.Fleet.IsDetailVisible);
            Assert.True(session.Fleet.IsTableOverflowing);
            Assert.Contains("表格可横向滚动", session.Fleet.TableHintText, StringComparison.Ordinal);
            Assert.Contains("身份详情已收起", session.Fleet.TableHintText, StringComparison.Ordinal);
            Assert.Equal("身份详情", session.Fleet.DetailToggleText);

            session.Fleet.UpdateViewport(1800);
            Assert.True(session.Fleet.IsDetailVisible);
            Assert.False(session.Fleet.IsTableOverflowing);
            Assert.Equal("收起详情", session.Fleet.DetailToggleText);
        }

        /// <summary>
        /// Toggle details command flips the panel.
        /// </summary>
        [Fact]
        public void ToggleDetailsCommandFlipsThePanel()
        {
            using var session = new FrontendTestSession();
            session.Fleet.Load(session.Service.Snapshot);
            Assert.True(session.Fleet.IsDetailVisible);

            session.Fleet.ToggleDetailsCommand.Execute(null);
            Assert.False(session.Fleet.IsDetailVisible);
            session.Fleet.ToggleDetailsCommand.Execute(null);
            Assert.True(session.Fleet.IsDetailVisible);
        }

        /// <summary>
        /// Creates node.
        /// </summary>
        /// <param name="configuration">The configuration.</param>
        /// <returns>The computed result.</returns>
        private static NodeItemViewModel CreateNode(NodeConfiguration configuration)
        {
            return new NodeItemViewModel(
                configuration.Name,
                configuration,
                configuration.Identity ?? new NodeIdentity(),
                nodeBlockCount: 0,
                protocolCount: 0,
                globalBlockCount: 0);
        }
    }
}
