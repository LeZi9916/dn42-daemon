using CommunityToolkit.Mvvm.ComponentModel;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Frontend.Services;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>
    /// Read-only peer information shown in the right hand panel of the "Peer 管理" page. Editing
    /// happens in <c>PeerEditorWindow</c>; this view model only presents the stored block together
    /// with the protocol the daemon would generate for the selected node.
    /// </summary>
    public sealed partial class PeerDetailsViewModel : ObservableObject
    {
        private const string Empty = "—";

        [ObservableProperty]
        private bool _hasPeer;

        [ObservableProperty]
        private bool _isManaged;

        [ObservableProperty]
        private bool _isRaw;

        [ObservableProperty]
        private bool _isGlobal;

        [ObservableProperty]
        private string _nameText = Empty;

        [ObservableProperty]
        private string _scopeText = Empty;

        [ObservableProperty]
        private string _blockIdText = Empty;

        [ObservableProperty]
        private string _blockKindText = Empty;

        [ObservableProperty]
        private string _enabledText = Empty;

        [ObservableProperty]
        private string _templateText = Empty;

        [ObservableProperty]
        private string _descriptionText = Empty;

        [ObservableProperty]
        private string _remoteAddressText = Empty;

        [ObservableProperty]
        private string _remoteAsText = Empty;

        [ObservableProperty]
        private string _localAsText = Empty;

        [ObservableProperty]
        private string _sourceAddressText = Empty;

        [ObservableProperty]
        private string _sessionStateText = "未刷新";

        [ObservableProperty]
        private string _sessionSinceText = string.Empty;

        [ObservableProperty]
        private string _sessionInfoText = string.Empty;

        [ObservableProperty]
        private string _ipv4ChannelText = Empty;

        [ObservableProperty]
        private string _ipv6ChannelText = Empty;

        [ObservableProperty]
        private string _flagsText = Empty;

        [ObservableProperty]
        private string _parseWarningText = string.Empty;

        [ObservableProperty]
        private bool _hasParseWarning;

        [ObservableProperty]
        private string _rawContentText = string.Empty;

        [ObservableProperty]
        private string _protocolText = string.Empty;

        [ObservableProperty]
        private string _protocolStatusText = "尚未生成 protocol 预览。";

        [ObservableProperty]
        private string _protocolIssuesText = string.Empty;

        [ObservableProperty]
        private bool _hasProtocolIssues;

        [ObservableProperty]
        private bool _hasProtocolError;

        [ObservableProperty]
        private string _syntaxText = string.Empty;

        public void Load(
            PeerRowViewModel? peer,
            NodeConfiguration? node,
            IReadOnlyDictionary<string, string>? variables)
        {
            var values = variables ?? BuildValues(node);
            Reset();

            if (peer is null)
            {
                ProtocolStatusText = "选择一个 Peer 查看信息。";
                return;
            }

            HasPeer = true;
            IsManaged = peer.IsManaged;
            IsRaw = peer.IsRaw;
            IsGlobal = peer.IsGlobal;
            NameText = ValueOrDash(peer.Name);
            ScopeText = peer.ScopeLabel;
            BlockIdText = peer.Block.Id;
            BlockKindText = peer.Block.KindLabel;
            EnabledText = peer.Block.Enabled ? "启用" : "停用";
            TemplateText = string.IsNullOrWhiteSpace(peer.Template) || peer.Template == Empty
                ? "无模板"
                : peer.Template;
            DescriptionText = ValueOrDash(peer.Description);
            RemoteAddressText = ValueOrDash(peer.RemoteAddress);
            RemoteAsText = ValueOrDash(peer.RemoteAs);
            SessionStateText = peer.StateText;
            SessionSinceText = peer.SinceText;
            SessionInfoText = peer.SessionInfo;
            ParseWarningText = peer.ParseWarning;
            HasParseWarning = peer.HasParseWarning;
            RawContentText = peer.Block.Content;

            var definition = peer.GetDefinition();
            if (definition is null)
            {
                Ipv4ChannelText = Empty;
                Ipv6ChannelText = Empty;
                FlagsText = Empty;
            }
            else
            {
                LocalAsText = ValueOrDash(definition.LocalAs);
                SourceAddressText = ValueOrDash(definition.SourceAddress);
                Ipv4ChannelText = DescribeChannel(definition.Ipv4);
                Ipv6ChannelText = DescribeChannel(definition.Ipv6);
                FlagsText = DescribeFlags(definition);
            }

            var preview = PeerProtocolPreviewBuilder.Build(definition, peer.Block.Content, values);
            ProtocolText = preview.Success ? preview.ProtocolText : string.Empty;
            ProtocolStatusText = preview.StatusText;
            HasProtocolError = !preview.Success;
            ProtocolIssuesText = preview.IssuesText;
            HasProtocolIssues = preview.HasIssues;
            SyntaxText = preview.SyntaxText;
        }

        private void Reset()
        {
            HasPeer = false;
            IsManaged = false;
            IsRaw = false;
            IsGlobal = false;
            NameText = Empty;
            ScopeText = Empty;
            BlockIdText = Empty;
            BlockKindText = Empty;
            EnabledText = Empty;
            TemplateText = Empty;
            DescriptionText = Empty;
            RemoteAddressText = Empty;
            RemoteAsText = Empty;
            LocalAsText = Empty;
            SourceAddressText = Empty;
            SessionStateText = "未刷新";
            SessionSinceText = string.Empty;
            SessionInfoText = string.Empty;
            Ipv4ChannelText = Empty;
            Ipv6ChannelText = Empty;
            FlagsText = Empty;
            ParseWarningText = string.Empty;
            HasParseWarning = false;
            RawContentText = string.Empty;
            ProtocolText = string.Empty;
            ProtocolStatusText = "尚未生成 protocol 预览。";
            ProtocolIssuesText = string.Empty;
            HasProtocolIssues = false;
            HasProtocolError = false;
            SyntaxText = string.Empty;
        }

        private static Dictionary<string, string> BuildValues(NodeConfiguration? node)
        {
            return node is null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : new Dictionary<string, string>(BirdVariableRenderer.BuildValues(node), StringComparer.Ordinal);
        }

        private static string DescribeChannel(BirdPeerChannel channel)
        {
            if (!channel.Enabled)
            {
                return "未启用";
            }

            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(channel.Table))
            {
                parts.Add("table " + channel.Table.Trim());
            }

            if (!string.IsNullOrWhiteSpace(channel.Import))
            {
                parts.Add("import " + channel.Import.Trim());
            }

            if (!string.IsNullOrWhiteSpace(channel.Export))
            {
                parts.Add("export " + channel.Export.Trim());
            }

            if (!string.IsNullOrWhiteSpace(channel.Extra))
            {
                parts.Add("额外通道语句");
            }

            return parts.Count == 0 ? "已启用（无字段覆盖）" : string.Join(" · ", parts);
        }

        private static string DescribeFlags(BirdPeerDefinition definition)
        {
            var parts = new List<string>();
            if (definition.Passive)
            {
                parts.Add("被动模式");
            }

            if (definition.Multihop)
            {
                parts.Add(definition.MultihopHops is > 0
                    ? "多跳 " + definition.MultihopHops.Value.ToString(CultureInfo.InvariantCulture)
                    : "多跳");
            }

            if (definition.Bfd)
            {
                parts.Add("BFD");
            }

            if (definition.HoldTime is >= 0)
            {
                parts.Add("hold " + definition.HoldTime.Value.ToString(CultureInfo.InvariantCulture));
            }

            if (definition.KeepaliveTime is >= 0)
            {
                parts.Add("keepalive " + definition.KeepaliveTime.Value.ToString(CultureInfo.InvariantCulture));
            }

            return parts.Count == 0 ? "使用全局/模板默认" : string.Join(" · ", parts);
        }

        private static string ValueOrDash(string? value)
        {
            return string.IsNullOrWhiteSpace(value) || value == Empty ? Empty : value;
        }
    }
}
