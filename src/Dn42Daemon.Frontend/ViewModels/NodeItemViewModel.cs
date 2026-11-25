using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Frontend.Services;
using System.Collections.ObjectModel;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>
    /// View model that manages node Item state and user interactions.
    /// </summary>
    public sealed partial class NodeItemViewModel : ObservableObject
    {
        /// <summary>
        /// Backing field that stores the connect.
        /// </summary>
        private readonly Func<NodeItemViewModel, Task>? _connect;
        /// <summary>
        /// Backing field that stores the disconnect.
        /// </summary>
        private readonly Func<NodeItemViewModel, Task>? _disconnect;
        /// <summary>
        /// Backing field that stores the endpoint.
        /// </summary>
        private readonly string? _endpoint;

        /// <summary>
        /// Initializes a new instance of the NodeItemViewModel class.
        /// </summary>
        /// <param name="name">The name to use.</param>
        /// <param name="configuration">The configuration.</param>
        /// <param name="identity">The identity.</param>
        /// <param name="nodeBlockCount">The node Block Count.</param>
        /// <param name="protocolCount">The protocol Count.</param>
        /// <param name="globalBlockCount">The global Block Count.</param>
        /// <param name="isConnected">Whether is Connected should be applied.</param>
        /// <param name="connect">The optional connect.</param>
        /// <param name="disconnect">The optional disconnect.</param>
        /// <param name="endpoint">The optional endpoint.</param>
        public NodeItemViewModel(
            string name,
            NodeConfiguration configuration,
            NodeIdentity identity,
            int nodeBlockCount,
            int protocolCount,
            int globalBlockCount,
            bool isConnected = false,
            Func<NodeItemViewModel, Task>? connect = null,
            Func<NodeItemViewModel, Task>? disconnect = null,
            string? endpoint = null)
        {
            Name = name;
            Configuration = configuration;
            Identity = identity;
            NodeBlockCount = nodeBlockCount;
            ProtocolCount = protocolCount;
            GlobalBlockCount = globalBlockCount;
            _isConnected = isConnected;
            _connect = connect;
            _disconnect = disconnect;
            _endpoint = endpoint;
        }

        /// <summary>
        /// Gets or sets the name.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Gets or sets the configuration.
        /// </summary>
        public NodeConfiguration Configuration { get; }

        /// <summary>
        /// Gets or sets the identity.
        /// </summary>
        public NodeIdentity Identity { get; }

        /// <summary>
        /// Gets or sets the node Block Count.
        /// </summary>
        public int NodeBlockCount { get; }

        /// <summary>
        /// Gets or sets the protocol Count.
        /// </summary>
        public int ProtocolCount { get; }

        /// <summary>
        /// Gets or sets the global Block Count.
        /// </summary>
        public int GlobalBlockCount { get; }

        /// <summary>
        /// Backing field for the is Connected observable property.
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ConnectionStateText))]
        [NotifyPropertyChangedFor(nameof(CanConnect))]
        private bool _isConnected;

        /// <summary>
        /// Gets a value indicating whether connect is allowed.
        /// </summary>
        public bool CanConnect => !IsConnected;

        /// <summary>
        /// Gets or sets the connection State Text.
        /// </summary>
        public string ConnectionStateText => IsConnected ? "已连接" : "未连接";

        /// <summary>
        /// Gets or sets the asn Label.
        /// </summary>
        public string AsnLabel => Identity.InternalAsn == 0
            ? "—"
            : "AS" + Identity.InternalAsn.ToString(CultureInfo.InvariantCulture);

        /// <summary>
        /// Gets or sets the ipv4 Label.
        /// </summary>
        public string Ipv4Label => ValueOrDash(Identity.OwnIpv4);

        /// <summary>
        /// Gets or sets the ipv6 Label.
        /// </summary>
        public string Ipv6Label => ValueOrDash(Identity.OwnIpv6);

        /// <summary>
        /// Gets or sets the inet Ipv4 Label.
        /// </summary>
        public string InetIpv4Label => ValueOrDash(Identity.Inet.OwnIpv4);

        /// <summary>
        /// Gets or sets the inet Ipv6 Label.
        /// </summary>
        public string InetIpv6Label => ValueOrDash(Identity.Inet.OwnIpv6);

        /// <summary>
        /// Gets or sets the inet Member Label.
        /// </summary>
        public string InetMemberLabel => Identity.Inet.Member ? "是" : "否";

        /// <summary>
        /// Gets or sets the node Id Label.
        /// </summary>
        public string NodeIdLabel => NumberOrDash(Identity.NodeId);

        /// <summary>
        /// Gets or sets the region Label.
        /// </summary>
        public string RegionLabel => NumberOrDash(Identity.Region);

        /// <summary>
        /// Gets or sets the country Label.
        /// </summary>
        public string CountryLabel => NumberOrDash(Identity.Country);

        /// <summary>
        /// Gets or sets the min Bandwidth Label.
        /// </summary>
        public string MinBandwidthLabel => NumberOrDash(Identity.MinBandwidth);

        /// <summary>
        /// Gets or sets the router Id Label.
        /// </summary>
        public string RouterIdLabel => ValueOrDash(Identity.RouterId);

        /// <summary>
        /// Gets or sets the route Origin Label.
        /// </summary>
        public string RouteOriginLabel => ValueOrDash(Identity.RouteOriginLargeCommunity);

        /// <summary>
        /// Gets or sets the source Label.
        /// </summary>
        public string SourceLabel => Identity.Source == IdentitySource.File ? "id.conf 文件" : "表单";

        /// <summary>
        /// Gets or sets the extra Defines Label.
        /// </summary>
        public string ExtraDefinesLabel => Identity.ExtraDefines.Count == 0
            ? "无"
            : Identity.ExtraDefines.Count.ToString(CultureInfo.InvariantCulture) + " 项";

        /// <summary>
        /// Gets or sets the block Summary.
        /// </summary>
        public string BlockSummary => $"节点块 {NodeBlockCount} · 协议 {ProtocolCount} · 全局块 {GlobalBlockCount}";

        /// <summary>Daemon endpoint as shown in the node list: direct URL or SSH tunnel target.</summary>
        public string EndpointLabel => _endpoint ?? NodeEndpoint.Describe(Configuration.Connection);

        /// <summary>
        /// Cells for the configured columns, rendered from this node's identity, counters and
        /// variables. The node name and the action buttons are rendered by the view template.
        /// </summary>
        public ObservableCollection<NodeListCellViewModel> Cells { get; } = [];

        /// <summary>
        /// Width of the name column for this row. Kept in sync by the fleet view model so the header
        /// and every row use identical widths when the table scrolls horizontally.
        /// </summary>
        [ObservableProperty]
        private double _nameColumnWidth = NodeListColumnViewModel.DefaultNameColumnWidth;

        /// <summary>
        /// Applies the columns.
        /// </summary>
        /// <param name="columns">The columns.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        public void ApplyColumns(IReadOnlyList<NodeListColumnViewModel> columns)
        {
            ArgumentNullException.ThrowIfNull(columns);

            Cells.Clear();
            if (columns.Count == 0)
            {
                return;
            }

            var values = BirdVariableRenderer.BuildValues(Configuration);
            foreach (var column in columns)
            {
                Cells.Add(column.IsCustom
                    ? BuildCustomCell(column, values)
                    : BuildBuiltInCell(column));
            }
        }

        /// <summary>
        /// Builds the built In Cell.
        /// </summary>
        /// <param name="column">The column.</param>
        /// <returns>The resulting node List Cell View Model.</returns>
        private NodeListCellViewModel BuildBuiltInCell(NodeListColumnViewModel column)
        {
            var text = column.Id switch
            {
                NodeListColumnViewModel.AsnColumnId => AsnLabel,
                NodeListColumnViewModel.Ipv4ColumnId => Ipv4Label,
                NodeListColumnViewModel.Ipv6ColumnId => Ipv6Label,
                NodeListColumnViewModel.EndpointColumnId => EndpointLabel,
                NodeListColumnViewModel.BlocksColumnId => NodeBlockCount.ToString(CultureInfo.InvariantCulture),
                NodeListColumnViewModel.ProtocolsColumnId => ProtocolCount.ToString(CultureInfo.InvariantCulture),
                _ => "—"
            };
            return new NodeListCellViewModel(text, column, text);
        }

        /// <summary>
        /// Builds the custom Cell.
        /// </summary>
        /// <param name="column">The column.</param>
        /// <param name="values">The values.</param>
        /// <returns>The resulting node List Cell View Model.</returns>
        private static NodeListCellViewModel BuildCustomCell(
            NodeListColumnViewModel column,
            IReadOnlyDictionary<string, string> values)
        {
            var render = BirdVariableRenderer.Render(column.Template, values);
            if (!render.Success)
            {
                var issue = render.Issues.Count > 0 ? render.Issues[0] : null;
                return new NodeListCellViewModel(
                    "—",
                    column,
                    issue?.Message ?? "自定义列模板中的变量无法解析。");
            }

            var text = render.Text.Trim();
            if (text.Length == 0)
            {
                text = "—";
            }

            return new NodeListCellViewModel(text, column, text);
        }

        /// <summary>
        /// Performs connect Async.
        /// </summary>
        /// <returns>The task.</returns>
        [RelayCommand(CanExecute = nameof(CanConnectNode))]
        private Task ConnectAsync()
        {
            return _connect?.Invoke(this) ?? Task.CompletedTask;
        }

        /// <summary>
        /// Performs disconnect Async.
        /// </summary>
        /// <returns>The task.</returns>
        [RelayCommand(CanExecute = nameof(CanDisconnectNode))]
        private Task DisconnectAsync()
        {
            return _disconnect?.Invoke(this) ?? Task.CompletedTask;
        }

        /// <summary>
        /// Determines whether connect Node.
        /// </summary>
        /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
        private bool CanConnectNode()
        {
            return CanConnect;
        }

        /// <summary>
        /// Determines whether disconnect Node.
        /// </summary>
        /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
        private bool CanDisconnectNode()
        {
            return IsConnected;
        }

        /// <summary>
        /// Handles the is Connected Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        partial void OnIsConnectedChanged(bool value)
        {
            ConnectCommand.NotifyCanExecuteChanged();
            DisconnectCommand.NotifyCanExecuteChanged();
        }

        /// <summary>
        /// Performs value Or Dash.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        /// <returns>The string.</returns>
        private static string ValueOrDash(string? value)
        {
            return string.IsNullOrWhiteSpace(value) ? "—" : value;
        }

        /// <summary>
        /// Performs number Or Dash.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        /// <returns>The string.</returns>
        private static string NumberOrDash(int value)
        {
            return value == 0 ? "—" : value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
