using CommunityToolkit.Mvvm.ComponentModel;
using Dn42Daemon.Contracts.Models;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>ComboBox item for <see cref="InterfaceKind"/>.</summary>
    public sealed class InterfaceKindOption
    {
        public InterfaceKindOption(InterfaceKind kind, string label)
        {
            Kind = kind;
            Label = label;
        }

        public InterfaceKind Kind { get; }

        public string Label { get; }

        public override string ToString() => Label;
    }

    /// <summary>ComboBox item for <see cref="TunnelKind"/>.</summary>
    public sealed class TunnelKindOption
    {
        public TunnelKindOption(TunnelKind kind, string label)
        {
            Kind = kind;
            Label = label;
        }

        public TunnelKind Kind { get; }

        public string Label { get; }

        public override string ToString() => Label;
    }

    /// <summary>ComboBox item for <see cref="DesiredPresence"/>.</summary>
    public sealed class DesiredStateOption
    {
        public DesiredStateOption(DesiredPresence state, string label)
        {
            State = state;
            Label = label;
        }

        public DesiredPresence State { get; }

        public string Label { get; }

        public override string ToString() => Label;
    }

    public static class NetworkOptions
    {
        public static IReadOnlyList<InterfaceKindOption> InterfaceKinds { get; } =
        [
            new InterfaceKindOption(InterfaceKind.Dummy, "Dummy（虚拟）"),
            new InterfaceKindOption(InterfaceKind.Anycast, "Anycast"),
            new InterfaceKindOption(InterfaceKind.Physical, "物理网卡")
        ];

        public static IReadOnlyList<TunnelKindOption> TunnelKinds { get; } =
        [
            new TunnelKindOption(TunnelKind.WireGuard, "WireGuard"),
            new TunnelKindOption(TunnelKind.Gre, "GRE"),
            new TunnelKindOption(TunnelKind.IpIp, "IPIP")
        ];

        public static IReadOnlyList<DesiredStateOption> DesiredStates { get; } =
        [
            new DesiredStateOption(DesiredPresence.Up, "up（启用）"),
            new DesiredStateOption(DesiredPresence.Down, "down（保留但不启用）"),
            new DesiredStateOption(DesiredPresence.Absent, "absent（移除）")
        ];

        public static InterfaceKindOption InterfaceKindOf(InterfaceKind kind)
        {
            return InterfaceKinds.First(option => option.Kind == kind);
        }

        public static TunnelKindOption TunnelKindOf(TunnelKind kind)
        {
            return TunnelKinds.First(option => option.Kind == kind);
        }

        public static DesiredStateOption DesiredStateOf(DesiredPresence state)
        {
            return DesiredStates.First(option => option.State == state);
        }
    }

    /// <summary>Editable address row used by the interface editor.</summary>
    public sealed partial class InterfaceAddressRowViewModel : ObservableObject
    {
        public InterfaceAddressRowViewModel()
        {
            RemoveCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(() => Removed?.Invoke(this));
        }

        public InterfaceAddressRowViewModel(InterfaceAddress address)
            : this()
        {
            ArgumentNullException.ThrowIfNull(address);
            CidrText = address.Cidr;
            Owned = address.Owned;
            ScopeText = address.Scope ?? string.Empty;
            LabelText = address.Label ?? string.Empty;
        }

        public CommunityToolkit.Mvvm.Input.IRelayCommand RemoveCommand { get; }

        /// <summary>Raised when the row's remove button is pressed; the editor owns the collection.</summary>
        public event Action<InterfaceAddressRowViewModel>? Removed;

        [ObservableProperty]
        private string _cidrText = string.Empty;

        [ObservableProperty]
        private bool _owned = true;

        [ObservableProperty]
        private string _scopeText = string.Empty;

        [ObservableProperty]
        private string _labelText = string.Empty;

        public InterfaceAddress ToModel()
        {
            return new InterfaceAddress
            {
                Cidr = CidrText.Trim(),
                Owned = Owned,
                Scope = string.IsNullOrWhiteSpace(ScopeText) ? null : ScopeText.Trim(),
                Label = string.IsNullOrWhiteSpace(LabelText) ? null : LabelText.Trim()
            };
        }
    }

    /// <summary>Editable WireGuard peer row used by the tunnel editor.</summary>
    public sealed partial class WireGuardPeerEditorViewModel : ObservableObject
    {
        public WireGuardPeerEditorViewModel()
        {
            RemoveCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(() => Removed?.Invoke(this));
            GeneratePresharedKeyCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(
                () => PresharedKeyRequested?.Invoke(this));
        }

        public WireGuardPeerEditorViewModel(WireGuardPeer peer)
            : this()
        {
            ArgumentNullException.ThrowIfNull(peer);
            PublicKey = peer.PublicKey;
            Endpoint = peer.Endpoint ?? string.Empty;
            AllowedIpsText = string.Join('\n', peer.AllowedIps);
            PresharedKeyRef = peer.PresharedKeyRef ?? string.Empty;
            KeepaliveText = peer.PersistentKeepalive?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
        }

        public CommunityToolkit.Mvvm.Input.IRelayCommand RemoveCommand { get; }

        public CommunityToolkit.Mvvm.Input.IRelayCommand GeneratePresharedKeyCommand { get; }

        public event Action<WireGuardPeerEditorViewModel>? Removed;

        public event Action<WireGuardPeerEditorViewModel>? PresharedKeyRequested;
        [ObservableProperty]
        private string _publicKey = string.Empty;

        [ObservableProperty]
        private string _endpoint = string.Empty;

        [ObservableProperty]
        private string _allowedIpsText = string.Empty;

        [ObservableProperty]
        private string _presharedKeyRef = string.Empty;

        [ObservableProperty]
        private string _keepaliveText = string.Empty;

        public WireGuardPeer ToModel()
        {
            int? keepalive = null;
            if (int.TryParse(
                    KeepaliveText.Trim(),
                    System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var parsed))
            {
                keepalive = parsed;
            }

            return new WireGuardPeer
            {
                PublicKey = PublicKey.Trim(),
                Endpoint = string.IsNullOrWhiteSpace(Endpoint) ? null : Endpoint.Trim(),
                PresharedKeyRef = string.IsNullOrWhiteSpace(PresharedKeyRef) ? null : PresharedKeyRef.Trim(),
                PersistentKeepalive = keepalive,
                AllowedIps =
                [
                    .. AllowedIpsText
                        .Split(['\n', '\r', ',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                ]
            };
        }
    }

    /// <summary>One parsed CIDR line list used by tunnel editors (one address per line).</summary>
    public static class TextLineList
    {
        public static List<string> Parse(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return [];
            }

            return
            [
                .. text.Split(['\n', '\r', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            ];
        }

        public static string Format(IEnumerable<string>? values)
        {
            return values is null ? string.Empty : string.Join(Environment.NewLine, values);
        }
    }
}
