using CommunityToolkit.Mvvm.ComponentModel;
using Dn42Daemon.Contracts.Models;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>ComboBox item for <see cref="InterfaceKind"/>.</summary>
    public sealed class InterfaceKindOption
    {
        /// <summary>
        /// Initializes a new instance of the InterfaceKindOption class.
        /// </summary>
        /// <param name="kind">The kind.</param>
        /// <param name="label">The label.</param>
        public InterfaceKindOption(InterfaceKind kind, string label)
        {
            Kind = kind;
            Label = label;
        }

        /// <summary>
        /// Gets or sets the kind.
        /// </summary>
        public InterfaceKind Kind { get; }

        /// <summary>
        /// Gets the display label for this option.
        /// </summary>
        public string Label { get; }

        /// <summary>
        /// Returns a string representation of the current object.
        /// </summary>
        /// <returns>A string representation of the current object.</returns>
        public override string ToString() => Label;
    }

    /// <summary>ComboBox item for <see cref="TunnelKind"/>.</summary>
    public sealed class TunnelKindOption
    {
        /// <summary>
        /// Initializes a new instance of the TunnelKindOption class.
        /// </summary>
        /// <param name="kind">The kind.</param>
        /// <param name="label">The label.</param>
        public TunnelKindOption(TunnelKind kind, string label)
        {
            Kind = kind;
            Label = label;
        }

        /// <summary>
        /// Gets or sets the kind.
        /// </summary>
        public TunnelKind Kind { get; }

        /// <summary>
        /// Gets the display label for this option.
        /// </summary>
        public string Label { get; }

        /// <summary>
        /// Returns a string representation of the current object.
        /// </summary>
        /// <returns>A string representation of the current object.</returns>
        public override string ToString() => Label;
    }

    /// <summary>ComboBox item for <see cref="DesiredPresence"/>.</summary>
    public sealed class DesiredStateOption
    {
        /// <summary>
        /// Initializes a new instance of the DesiredStateOption class.
        /// </summary>
        /// <param name="state">The state.</param>
        /// <param name="label">The label.</param>
        public DesiredStateOption(DesiredPresence state, string label)
        {
            State = state;
            Label = label;
        }

        /// <summary>
        /// Gets or sets the state.
        /// </summary>
        public DesiredPresence State { get; }

        /// <summary>
        /// Gets the display label for this option.
        /// </summary>
        public string Label { get; }

        /// <summary>
        /// Returns a string representation of the current object.
        /// </summary>
        /// <returns>A string representation of the current object.</returns>
        public override string ToString() => Label;
    }

    /// <summary>
    /// Represents network Options.
    /// </summary>
    public static class NetworkOptions
    {
        /// <summary>
        /// Gets or sets the interface Kinds.
        /// </summary>
        public static IReadOnlyList<InterfaceKindOption> InterfaceKinds { get; } =
        [
            new InterfaceKindOption(InterfaceKind.Dummy, "Dummy（虚拟）"),
            new InterfaceKindOption(InterfaceKind.Anycast, "Anycast"),
            new InterfaceKindOption(InterfaceKind.Physical, "物理网卡")
        ];

        /// <summary>
        /// Gets or sets the tunnel Kinds.
        /// </summary>
        public static IReadOnlyList<TunnelKindOption> TunnelKinds { get; } =
        [
            new TunnelKindOption(TunnelKind.WireGuard, "WireGuard"),
            new TunnelKindOption(TunnelKind.Gre, "GRE"),
            new TunnelKindOption(TunnelKind.IpIp, "IPIP")
        ];

        /// <summary>
        /// Gets or sets the desired States.
        /// </summary>
        public static IReadOnlyList<DesiredStateOption> DesiredStates { get; } =
        [
            new DesiredStateOption(DesiredPresence.Up, "up（启用）"),
            new DesiredStateOption(DesiredPresence.Down, "down（保留但不启用）"),
            new DesiredStateOption(DesiredPresence.Absent, "absent（移除）")
        ];

        /// <summary>
        /// Performs interface Kind Of.
        /// </summary>
        /// <param name="kind">The kind.</param>
        /// <returns>The interface Kind Option.</returns>
        public static InterfaceKindOption InterfaceKindOf(InterfaceKind kind)
        {
            return InterfaceKinds.First(option => option.Kind == kind);
        }

        /// <summary>
        /// Performs tunnel Kind Of.
        /// </summary>
        /// <param name="kind">The kind.</param>
        /// <returns>The tunnel Kind Option.</returns>
        public static TunnelKindOption TunnelKindOf(TunnelKind kind)
        {
            return TunnelKinds.First(option => option.Kind == kind);
        }

        /// <summary>
        /// Performs desired State Of.
        /// </summary>
        /// <param name="state">The state.</param>
        /// <returns>The desired State Option.</returns>
        public static DesiredStateOption DesiredStateOf(DesiredPresence state)
        {
            return DesiredStates.First(option => option.State == state);
        }
    }

    /// <summary>Editable address row used by the interface editor.</summary>
    public sealed partial class InterfaceAddressRowViewModel : ObservableObject
    {
        /// <summary>
        /// Initializes a new instance of the InterfaceAddressRowViewModel class.
        /// </summary>
        public InterfaceAddressRowViewModel()
        {
            RemoveCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(() => Removed?.Invoke(this));
        }

        /// <summary>
        /// Initializes a new instance of the InterfaceAddressRowViewModel class.
        /// </summary>
        /// <param name="address">The address.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        public InterfaceAddressRowViewModel(InterfaceAddress address)
            : this()
        {
            ArgumentNullException.ThrowIfNull(address);
            CidrText = address.Cidr;
            Owned = address.Owned;
            ScopeText = address.Scope ?? string.Empty;
            LabelText = address.Label ?? string.Empty;
        }

        /// <summary>
        /// Gets or sets the remove Command.
        /// </summary>
        public CommunityToolkit.Mvvm.Input.IRelayCommand RemoveCommand { get; }

        /// <summary>Raised when the row's remove button is pressed; the editor owns the collection.</summary>
        public event Action<InterfaceAddressRowViewModel>? Removed;

        /// <summary>
        /// Backing field for the cidr Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _cidrText = string.Empty;

        /// <summary>
        /// Backing field for the owned observable property.
        /// </summary>
        [ObservableProperty]
        private bool _owned = true;

        /// <summary>
        /// Backing field for the scope Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _scopeText = string.Empty;

        /// <summary>
        /// Backing field for the label Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _labelText = string.Empty;

        /// <summary>
        /// Performs to Model.
        /// </summary>
        /// <returns>The interface Address.</returns>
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
        /// <summary>
        /// Initializes a new instance of the WireGuardPeerEditorViewModel class.
        /// </summary>
        public WireGuardPeerEditorViewModel()
        {
            RemoveCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(() => Removed?.Invoke(this));
            GeneratePresharedKeyCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(
                () => PresharedKeyRequested?.Invoke(this));
        }

        /// <summary>
        /// Initializes a new instance of the WireGuardPeerEditorViewModel class.
        /// </summary>
        /// <param name="peer">The peer to process.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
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

        /// <summary>
        /// Gets or sets the remove Command.
        /// </summary>
        public CommunityToolkit.Mvvm.Input.IRelayCommand RemoveCommand { get; }

        /// <summary>
        /// Gets or sets the generate Preshared Key Command.
        /// </summary>
        public CommunityToolkit.Mvvm.Input.IRelayCommand GeneratePresharedKeyCommand { get; }

        /// <summary>
        /// Raised when removed occurs.
        /// </summary>
        public event Action<WireGuardPeerEditorViewModel>? Removed;

        /// <summary>
        /// Raised when preshared Key Requested occurs.
        /// </summary>
        public event Action<WireGuardPeerEditorViewModel>? PresharedKeyRequested;
        /// <summary>
        /// Backing field for the public Key observable property.
        /// </summary>
        [ObservableProperty]
        private string _publicKey = string.Empty;

        /// <summary>
        /// Backing field for the endpoint observable property.
        /// </summary>
        [ObservableProperty]
        private string _endpoint = string.Empty;

        /// <summary>
        /// Backing field for the allowed Ips Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _allowedIpsText = string.Empty;

        /// <summary>
        /// Backing field for the preshared Key Ref observable property.
        /// </summary>
        [ObservableProperty]
        private string _presharedKeyRef = string.Empty;

        /// <summary>
        /// Backing field for the keepalive Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _keepaliveText = string.Empty;

        /// <summary>
        /// Performs to Model.
        /// </summary>
        /// <returns>The wire Guard Peer.</returns>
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
        /// <summary>
        /// Performs parse.
        /// </summary>
        /// <param name="text">The optional text.</param>
        /// <returns>The collection of list&lt;string&gt;.</returns>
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

        /// <summary>
        /// Performs format.
        /// </summary>
        /// <param name="values">The optional values.</param>
        /// <returns>The string.</returns>
        public static string Format(IEnumerable<string>? values)
        {
            return values is null ? string.Empty : string.Join(Environment.NewLine, values);
        }
    }
}
