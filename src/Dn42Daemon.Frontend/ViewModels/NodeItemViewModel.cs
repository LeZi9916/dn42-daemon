using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Frontend.Services;
using System.Collections.ObjectModel;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels
{
    public sealed partial class NodeItemViewModel : ObservableObject
    {
        private readonly Func<NodeItemViewModel, Task>? _connect;
        private readonly Func<NodeItemViewModel, Task>? _disconnect;
        private readonly string? _endpoint;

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

        public string Name { get; }

        public NodeConfiguration Configuration { get; }

        public NodeIdentity Identity { get; }

        public int NodeBlockCount { get; }

        public int ProtocolCount { get; }

        public int GlobalBlockCount { get; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ConnectionStateText))]
        [NotifyPropertyChangedFor(nameof(CanConnect))]
        private bool _isConnected;

        public bool CanConnect => !IsConnected;

        public string ConnectionStateText => IsConnected ? "已连接" : "未连接";

        public string AsnLabel => Identity.InternalAsn == 0
            ? "—"
            : "AS" + Identity.InternalAsn.ToString(CultureInfo.InvariantCulture);

        public string Ipv4Label => ValueOrDash(Identity.OwnIpv4);

        public string Ipv6Label => ValueOrDash(Identity.OwnIpv6);

        public string InetIpv4Label => ValueOrDash(Identity.Inet.OwnIpv4);

        public string InetIpv6Label => ValueOrDash(Identity.Inet.OwnIpv6);

        public string InetMemberLabel => Identity.Inet.Member ? "是" : "否";

        public string NodeIdLabel => NumberOrDash(Identity.NodeId);

        public string RegionLabel => NumberOrDash(Identity.Region);

        public string CountryLabel => NumberOrDash(Identity.Country);

        public string MinBandwidthLabel => NumberOrDash(Identity.MinBandwidth);

        public string RouterIdLabel => ValueOrDash(Identity.RouterId);

        public string RouteOriginLabel => ValueOrDash(Identity.RouteOriginLargeCommunity);

        public string SourceLabel => Identity.Source == IdentitySource.File ? "id.conf 文件" : "表单";

        public string ExtraDefinesLabel => Identity.ExtraDefines.Count == 0
            ? "无"
            : Identity.ExtraDefines.Count.ToString(CultureInfo.InvariantCulture) + " 项";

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

        [RelayCommand(CanExecute = nameof(CanConnectNode))]
        private Task ConnectAsync()
        {
            return _connect?.Invoke(this) ?? Task.CompletedTask;
        }

        [RelayCommand(CanExecute = nameof(CanDisconnectNode))]
        private Task DisconnectAsync()
        {
            return _disconnect?.Invoke(this) ?? Task.CompletedTask;
        }

        private bool CanConnectNode()
        {
            return CanConnect;
        }

        private bool CanDisconnectNode()
        {
            return IsConnected;
        }

        partial void OnIsConnectedChanged(bool value)
        {
            ConnectCommand.NotifyCanExecuteChanged();
            DisconnectCommand.NotifyCanExecuteChanged();
        }

        private static string ValueOrDash(string? value)
        {
            return string.IsNullOrWhiteSpace(value) ? "—" : value;
        }

        private static string NumberOrDash(int value)
        {
            return value == 0 ? "—" : value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
