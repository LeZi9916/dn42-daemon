using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Frontend.Services;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Dn42Daemon.Frontend.ViewModels
{
    public enum NodeListColumnKind
    {
        BuiltIn,
        Custom
    }

    /// <summary>
    /// One configurable column of the fleet node list. Built-in columns expose endpoint, ASN and
    /// block counts; custom columns render a user supplied template that may reference node
    /// variables (<c>{{NAME}}</c>) together with a user supplied header.
    /// </summary>
    public sealed partial class NodeListColumnViewModel : ObservableObject
    {
        public const string AsnColumnId = "asn";
        public const string Ipv4ColumnId = "ipv4";
        public const string Ipv6ColumnId = "ipv6";
        public const string EndpointColumnId = "endpoint";
        public const string BlocksColumnId = "blocks";
        public const string ProtocolsColumnId = "protocols";

        /// <summary>Width of the always visible node name column, before the user resizes it.</summary>
        public const double DefaultNameColumnWidth = NodeListColumnSetting.DefaultNameColumnWidth;

        public const double MinNameColumnWidth = NodeListColumnSetting.MinNameColumnWidth;

        public const double MaxNameColumnWidth = NodeListColumnSetting.MaxNameColumnWidth;

        /// <summary>Width of the fixed connect/disconnect action column.</summary>
        public const double ActionsColumnWidth = 100;

        private static readonly (string Id, string Header, string Hint, double Width, bool RightAligned, bool Visible)[] s_builtIns =
        [
            (AsnColumnId, "内部 ASN", "节点内部 ASN（INTAS）", 104, true, true),
            (Ipv4ColumnId, "IPv4", "节点 IPv4（OWNIP）", 140, false, true),
            (Ipv6ColumnId, "IPv6", "节点 IPv6（OWNIPv6）", 156, false, false),
            (EndpointColumnId, "Endpoint", "daemon 连接地址（直连或 SSH 隧道）", 200, false, true),
            (BlocksColumnId, "节点块", "节点配置块数量", 58, true, true),
            (ProtocolsColumnId, "协议", "BGP 协议块数量", 52, true, true)
        ];

        private string _header;
        private string _template;
        private double _width;

        public NodeListColumnViewModel(
            string id,
            NodeListColumnKind kind,
            string header,
            double width,
            bool isRightAligned,
            bool isVisible,
            string hint = "",
            string template = "")
        {
            Id = id;
            Kind = kind;
            _header = header;
            SetWidth(width);
            IsRightAligned = isRightAligned;
            _isVisible = isVisible;
            Hint = hint;
            _template = template;
        }

        public string Id { get; }

        public NodeListColumnKind Kind { get; }

        public bool IsCustom => Kind == NodeListColumnKind.Custom;

        /// <summary>
        /// Column width in device independent pixels. Raised on every change so the header cells and
        /// every node row (they bind to <see cref="NodeListCellViewModel.Column"/>) resize together.
        /// </summary>
        public double Width
        {
            get => _width;
            private set
            {
                var clamped = ClampWidth(value);
                if (!SetProperty(ref _width, clamped))
                {
                    return;
                }

                OnPropertyChanged(nameof(WidthText));
            }
        }

        /// <summary>Text form used by the column settings flyout.</summary>
        public string WidthText
        {
            get => _width.ToString("0", CultureInfo.InvariantCulture);
            set
            {
                if (double.TryParse(
                        (value ?? string.Empty).Trim(),
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out var parsed))
                {
                    SetWidth(parsed);
                    return;
                }

                // Reject invalid input without changing the width; reformat the box.
                OnPropertyChanged();
            }
        }

        public void SetWidth(double width)
        {
            Width = width;
        }

        public static double ClampWidth(double width)
        {
            if (double.IsNaN(width) || double.IsInfinity(width))
            {
                return NodeListColumnSetting.MinWidth;
            }

            return Math.Clamp(width, NodeListColumnSetting.MinWidth, NodeListColumnSetting.MaxWidth);
        }

        public static double ClampNameWidth(double width)
        {
            if (double.IsNaN(width) || double.IsInfinity(width))
            {
                return DefaultNameColumnWidth;
            }

            return Math.Clamp(width, MinNameColumnWidth, MaxNameColumnWidth);
        }

        public bool IsRightAligned { get; }

        public string Hint { get; }

        public string Header
        {
            get => _header;
            set
            {
                var text = (value ?? string.Empty).Trim();
                if (text.Length > NodeListColumnSetting.MaxHeaderLength)
                {
                    text = text[..NodeListColumnSetting.MaxHeaderLength];
                }

                if (!SetProperty(ref _header, text))
                {
                    return;
                }

                OnPropertyChanged(nameof(DisplayHeader));
            }
        }

        public string DisplayHeader => _header.Length == 0
            ? (IsCustom ? "自定义列" : Id)
            : _header;

        public string Template
        {
            get => _template;
            set
            {
                var text = (value ?? string.Empty).Trim();
                if (text.Length > NodeListColumnSetting.MaxTemplateLength)
                {
                    text = text[..NodeListColumnSetting.MaxTemplateLength];
                }

                if (!SetProperty(ref _template, text))
                {
                    return;
                }

                OnPropertyChanged(nameof(HasTemplateError));
                OnPropertyChanged(nameof(TemplateErrorText));
            }
        }

        [ObservableProperty]
        private bool _isVisible = true;

        public bool HasTemplateError => !IsCustom ? false : ValidateTemplate(_template).Length > 0;

        public string TemplateErrorText => IsCustom ? ValidateTemplate(_template) : string.Empty;

        /// <summary>Raised when the settings flyout asks to delete this custom column.</summary>
        public event EventHandler? RemoveRequested;

        [RelayCommand(CanExecute = nameof(CanRemove))]
        private void Remove()
        {
            RemoveRequested?.Invoke(this, EventArgs.Empty);
        }

        private bool CanRemove()
        {
            return IsCustom;
        }

        public NodeListColumnSetting ToSetting()
        {
            return new NodeListColumnSetting
            {
                Id = Id,
                Header = DisplayHeader,
                Width = Width,
                IsVisible = IsVisible,
                Template = IsCustom ? _template : string.Empty
            };
        }

        /// <summary>
        /// Builds the configured layout: built-in columns keep their canonical order and defaults,
        /// stored settings only override visibility/width; custom columns follow in stored order.
        /// </summary>
        public static List<NodeListColumnViewModel> CreateLayout(IEnumerable<NodeListColumnSetting>? settings)
        {
            var stored = new Dictionary<string, NodeListColumnSetting>(StringComparer.Ordinal);
            var custom = new List<NodeListColumnSetting>();
            var customIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var setting in settings ?? [])
            {
                var id = setting?.Id?.Trim() ?? string.Empty;
                if (id.Length == 0 || !stored.TryAdd(id, setting!))
                {
                    continue;
                }

                if (setting!.IsCustom && customIds.Add(id))
                {
                    custom.Add(setting);
                }
            }

            var columns = new List<NodeListColumnViewModel>();
            foreach (var builtIn in s_builtIns)
            {
                stored.TryGetValue(builtIn.Id, out var setting);
                var width = setting is { Width: > 0 } ? setting.Width : builtIn.Width;
                columns.Add(new NodeListColumnViewModel(
                    builtIn.Id,
                    NodeListColumnKind.BuiltIn,
                    builtIn.Header,
                    width,
                    builtIn.RightAligned,
                    setting?.IsVisible ?? builtIn.Visible,
                    builtIn.Hint));
            }

            for (var index = 0; index < custom.Count && index < NodeListColumnSetting.MaxCustomColumns; index++)
            {
                var setting = custom[index];
                var header = string.IsNullOrWhiteSpace(setting.Header)
                    ? "自定义 " + (index + 1).ToString(CultureInfo.InvariantCulture)
                    : setting.Header;
                columns.Add(new NodeListColumnViewModel(
                    setting.Id,
                    NodeListColumnKind.Custom,
                    header,
                    setting.Width > 0 ? setting.Width : NodeListColumnSetting.DefaultCustomWidth,
                    isRightAligned: false,
                    setting.IsVisible,
                    hint: "模板可使用节点变量，例如 {{OWNIP}}",
                    template: setting.Template));
            }

            return columns;
        }

        public static NodeListColumnViewModel CreateCustom(int sequence, string template = "{{OWNIP}}")
        {
            return new NodeListColumnViewModel(
                NodeListColumnSetting.CustomIdPrefix + Guid.NewGuid().ToString("N")[..8],
                NodeListColumnKind.Custom,
                "自定义 " + sequence.ToString(CultureInfo.InvariantCulture),
                NodeListColumnSetting.DefaultCustomWidth,
                isRightAligned: false,
                isVisible: true,
                hint: "模板可使用节点变量，例如 {{OWNIP}}",
                template: template);
        }

        /// <summary>
        /// Validates the custom template syntax: every <c>{{NAME}}</c> placeholder must be closed on
        /// the same line and use a legal variable name. Undefined variables are reported per node
        /// when the cell is rendered, because they depend on the selected node.
        /// </summary>
        public static string ValidateTemplate(string template)
        {
            var text = template ?? string.Empty;
            if (text.Trim().Length == 0)
            {
                return "模板不能为空，例如 {{OWNIP}}";
            }

            var index = 0;
            while (index < text.Length)
            {
                var open = text.IndexOf("{{", index, StringComparison.Ordinal);
                if (open < 0)
                {
                    if (text.IndexOf("}}", index, StringComparison.Ordinal) >= 0)
                    {
                        return "存在没有起始的 '}}'。";
                    }

                    break;
                }

                var stray = text.IndexOf("}}", index, StringComparison.Ordinal);
                if (stray >= 0 && stray < open)
                {
                    return "存在没有起始的 '}}'。";
                }

                var close = text.IndexOf("}}", open + 2, StringComparison.Ordinal);
                if (close < 0)
                {
                    return "占位符以 '{{' 开始但缺少 '}}'；占位符必须写在同一行。";
                }

                var name = text[(open + 2)..close].Trim(' ', '\t');
                if (!PlaceholderNameRegex().IsMatch(name))
                {
                    return "变量名“" + name + "”无效：需以字母或下划线开头，仅含字母、数字、下划线。";
                }

                index = close + 2;
            }

            return string.Empty;
        }

        [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.CultureInvariant)]
        private static partial Regex PlaceholderNameRegex();
    }

    /// <summary>
    /// One rendered cell of a fleet node list row. The cell keeps a reference to its column so header
    /// and rows share one live width: resizing the column updates every row without a rebuild.
    /// </summary>
    public sealed class NodeListCellViewModel
    {
        public NodeListCellViewModel(string text, NodeListColumnViewModel column, string toolTip = "")
        {
            Text = text;
            Column = column ?? throw new ArgumentNullException(nameof(column));
            ToolTip = toolTip;
        }

        public NodeListColumnViewModel Column { get; }

        public string Text { get; }

        public double Width => Column.Width;

        public bool IsRightAligned => Column.IsRightAligned;

        public string ToolTip { get; }
    }
}
