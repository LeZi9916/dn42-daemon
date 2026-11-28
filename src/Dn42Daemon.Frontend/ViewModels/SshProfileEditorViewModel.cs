using CommunityToolkit.Mvvm.ComponentModel;
using Dn42Daemon.Frontend.Services;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels;

/// <summary>Holds an editable copy of a node's locally enrolled SSH profile.</summary>
public sealed partial class SshProfileEditorViewModel : ObservableObject
{
    /// <summary>The originally loaded profile.</summary>
    private readonly ConnectionProfileModel? _original;

    /// <summary>The loaded form values, including those of a legacy profile.</summary>
    private readonly ConnectionProfileModel _initialValues;

    /// <summary>The SSH host or IP address.</summary>
    [ObservableProperty]
    private string _host;

    /// <summary>The SSH login account.</summary>
    [ObservableProperty]
    private string _user;

    /// <summary>The port field, which may be invalid during editing.</summary>
    [ObservableProperty]
    private string _portText;

    /// <summary>The pinned SSH host key fingerprint.</summary>
    [ObservableProperty]
    private string _hostFingerprint;

    /// <summary>The selected local key file.</summary>
    [ObservableProperty]
    private string _privateKeyPath;

    /// <summary>The specific SSH agent key to use.</summary>
    [ObservableProperty]
    private string _agentFingerprint;

    /// <summary>The selected authentication source index.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesAgent))]
    private int _keySourceIndex;

    /// <summary>Gets whether the form is using a key from the local agent.</summary>
    public bool UsesAgent => KeySourceIndex == 1;

    /// <summary>Creates an SSH draft for an existing node.</summary>
    /// <param name="nodeName">The node's immutable name.</param>
    /// <param name="profile">The original local profile, when one exists.</param>
    public SshProfileEditorViewModel(string nodeName, ConnectionProfileModel? profile)
    {
        _original = profile;
        _initialValues = profile ?? new ConnectionProfileModel { NodeName = nodeName };
        _host = _initialValues.SshHost;
        _user = _initialValues.SshUser;
        _portText = _initialValues.SshPort.ToString(CultureInfo.InvariantCulture);
        _hostFingerprint = _initialValues.SshHostKeyFingerprint;
        _privateKeyPath = _initialValues.SshPrivateKeyPath;
        _agentFingerprint = _initialValues.SshAgentKeyFingerprint;
        _keySourceIndex = _privateKeyPath.Length == 0 && _agentFingerprint.Length > 0 ? 1 : 0;
    }

    /// <summary>Validates edited fields and produces a profile only when effective settings change.</summary>
    /// <param name="profile">Receives the updated profile or null for an unchanged draft.</param>
    /// <returns>A validation error, or null if the draft is valid.</returns>
    public string? Validate(out ConnectionProfileModel? profile)
    {
        profile = null;
        var host = Host.Trim();
        var user = User.Trim();
        var pin = HostFingerprint.Trim();
        var privateKey = PrivateKeyPath.Trim();
        var agent = AgentFingerprint.Trim();
        var portText = PortText.Trim();
        var initialUsesAgent = _initialValues.SshPrivateKeyPath.Length == 0 &&
                               _initialValues.SshAgentKeyFingerprint.Length > 0;
        if (host == _initialValues.SshHost && user == _initialValues.SshUser &&
            pin == _initialValues.SshHostKeyFingerprint && privateKey == _initialValues.SshPrivateKeyPath &&
            agent == _initialValues.SshAgentKeyFingerprint &&
            portText == _initialValues.SshPort.ToString(CultureInfo.InvariantCulture) &&
            (UsesAgent == initialUsesAgent || _original is null && privateKey.Length == 0 && agent.Length == 0))
        {
            return null;
        }

        if (Uri.CheckHostName(host) == UriHostNameType.Unknown || user.Length == 0 || user.Any(char.IsWhiteSpace) ||
            !int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out var port) ||
            port is < 1 or > 65_535)
        {
            return "请填写有效的 SSH 主机、用户名和端口。";
        }

        if (!IsValidFingerprint(pin))
        {
            return "请输入已通过独立渠道核对的 SSH 主机 SHA256 指纹。";
        }

        privateKey = UsesAgent ? string.Empty : Environment.ExpandEnvironmentVariables(privateKey);
        agent = UsesAgent ? agent : string.Empty;
        if (UsesAgent ? !IsValidFingerprint(agent) : !Path.IsPathFullyQualified(privateKey) || !File.Exists(privateKey))
        {
            return UsesAgent ? "请输入 SSH agent 密钥的 SHA256 指纹。" : "请选择一个存在的本机私钥文件。";
        }

        var updated = new ConnectionProfileModel
        {
            NodeName = _initialValues.NodeName,
            SshHost = host,
            SshUser = user,
            SshPort = port,
            SshHostKeyFingerprint = pin,
            SshPrivateKeyPath = privateKey,
            SshAgentKeyFingerprint = agent
        };
        profile = updated == _original ? null : updated;
        return null;
    }

    /// <summary>Checks the canonical OpenSSH SHA-256 fingerprint notation.</summary>
    /// <param name="fingerprint">The text to validate.</param>
    /// <returns>True for a canonical SHA-256 fingerprint.</returns>
    private static bool IsValidFingerprint(string fingerprint)
    {
        if (fingerprint.Length != 50 || !fingerprint.StartsWith("SHA256:", StringComparison.Ordinal))
        {
            return false;
        }

        Span<byte> digest = stackalloc byte[32];
        return Convert.TryFromBase64String(fingerprint[7..] + "=", digest, out var written) &&
               written == digest.Length &&
               string.Equals(fingerprint[7..], Convert.ToBase64String(digest).TrimEnd('='), StringComparison.Ordinal);
    }
}
