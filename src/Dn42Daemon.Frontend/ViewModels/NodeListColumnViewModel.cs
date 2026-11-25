using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Frontend.Services;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>
    /// Defines the supported node List Column Kind values.
    /// </summary>
    public enum NodeListColumnKind
    {
        /// <summary>
        /// Represents the built In value.
        /// </summary>
        BuiltIn,
        /// <summary>
        /// Represents the custom value.
        /// </summary>
        Custom
    }

    /// <summary>
    /// One configurable column of the fleet node list. Built-in columns expose endpoint, ASN and
    /// block counts; custom columns render a user supplied template that may reference node
    /// variables (<c>{{NAME}}</c>) together with a user supplied header.
    /// </summary>
    public sealed partial class NodeListColumnViewModel : ObservableObject
    {
        /// <summary>
        /// Defines the asn Column Id constant.
        /// </summary>
        public const string AsnColumnId = "asn";
        /// <summary>
        /// Defines the ipv4 Column Id constant.
        /// </summary>
        public const string Ipv4ColumnId = "ipv4";
        /// <summary>
        /// Defines the ipv6 Column Id constant.
        /// </summary>
        public const string Ipv6ColumnId = "ipv6";
        /// <summary>
        /// Defines the endpoint Column Id constant.
        /// </summary>
        public const string EndpointColumnId = "endpoint";
        /// <summary>
        /// Defines the blocks Column Id constant.
        /// </summary>
        public const string BlocksColumnId = "blocks";
        /// <summary>
        /// Defines the protocols Column Id constant.
        /// </summary>
        public const string ProtocolsColumnId = "protocols";

        /// <summary>Width of the always visible node name column, before the user resizes it.</summary>
        public const double DefaultNameColumnWidth = NodeListColumnSetting.DefaultNameColumnWidth;

        /// <summary>
        /// Defines the min Name Column Width constant.
        /// </summary>
        public const double MinNameColumnWidth = NodeListColumnSetting.MinNameColumnWidth;

        /// <summary>
        /// Defines the max Name Column Width constant.
        /// </summary>
        public const double MaxNameColumnWidth = NodeListColumnSetting.MaxNameColumnWidth;

        /// <summary>Width of the fixed connect/disconnect action column.</summary>
        public const double ActionsColumnWidth = 100;

        /// <summary>
        /// Shared static state for built Ins.
        /// </summary>
        private static readonly (string Id, string Header, string Hint, double Width, bool RightAligned, bool Visible)[] s_builtIns =
        [
            (AsnColumnId, "内部 ASN", "节点内部 ASN（INTAS）", 104, true, true),
            (Ipv4ColumnId, "IPv4", "节点 IPv4（OWNIP）", 140, false, true),
            (Ipv6ColumnId, "IPv6", "节点 IPv6（OWNIPv6）", 156, false, false),
            (EndpointColumnId, "Endpoint", "daemon 连接地址（直连或 SSH 隧道）", 200, false, true),
            (BlocksColumnId, "节点块", "节点配置块数量", 58, true, true),
            (ProtocolsColumnId, "协议", "BGP 协议块数量", 52, true, true)
        ];

        /// <summary>
        /// Backing field that stores the header.
        /// </summary>
        private string _header;
        /// <summary>
        /// Backing field that stores the template.
        /// </summary>
        private string _template;
        /// <summary>
        /// Backing field that stores the width.
        /// </summary>
        private double _width;

        /// <summary>
        /// Initializes a new instance of the NodeListColumnViewModel class.
        /// </summary>
        /// <param name="id">The id.</param>
        /// <param name="kind">The kind.</param>
        /// <param name="header">The header.</param>
        /// <param name="width">The width.</param>
        /// <param name="isRightAligned">Whether is Right Aligned should be applied.</param>
        /// <param name="isVisible">Whether is Visible should be applied.</param>
        /// <param name="hint">The hint.</param>
        /// <param name="template">The template.</param>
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

        /// <summary>
        /// Gets or sets the id.
        /// </summary>
        public string Id { get; }

        /// <summary>
        /// Gets or sets the kind.
        /// </summary>
        public NodeListColumnKind Kind { get; }

        /// <summary>
        /// Gets a value indicating whether custom is active.
        /// </summary>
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

        /// <summary>
        /// Sets the width.
        /// </summary>
        /// <param name="width">The width.</param>
        public void SetWidth(double width)
        {
            Width = width;
        }

        /// <summary>
        /// Performs clamp Width.
        /// </summary>
        /// <param name="width">The width.</param>
        /// <returns>The double.</returns>
        public static double ClampWidth(double width)
        {
            if (double.IsNaN(width) || double.IsInfinity(width))
            {
                return NodeListColumnSetting.MinWidth;
            }

            return Math.Clamp(width, NodeListColumnSetting.MinWidth, NodeListColumnSetting.MaxWidth);
        }

        /// <summary>
        /// Performs clamp Name Width.
        /// </summary>
        /// <param name="width">The width.</param>
        /// <returns>The double.</returns>
        public static double ClampNameWidth(double width)
        {
            if (double.IsNaN(width) || double.IsInfinity(width))
            {
                return DefaultNameColumnWidth;
            }

            return Math.Clamp(width, MinNameColumnWidth, MaxNameColumnWidth);
        }

        /// <summary>
        /// Gets a value indicating whether right Aligned is active.
        /// </summary>
        public bool IsRightAligned { get; }

        /// <summary>
        /// Gets or sets the hint.
        /// </summary>
        public string Hint { get; }

        /// <summary>
        /// Gets or sets the header.
        /// </summary>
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

        /// <summary>
        /// Gets or sets the display Header.
        /// </summary>
        public string DisplayHeader => _header.Length == 0
            ? (IsCustom ? "自定义列" : Id)
            : _header;

        /// <summary>
        /// Gets or sets the template.
        /// </summary>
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

        /// <summary>
        /// Backing field for the is Visible observable property.
        /// </summary>
        [ObservableProperty]
        private bool _isVisible = true;

        /// <summary>
        /// Gets a value indicating whether template Error is available.
        /// </summary>
        public bool HasTemplateError => !IsCustom ? false : ValidateTemplate(_template).Length > 0;

        /// <summary>
        /// Gets or sets the template Error Text.
        /// </summary>
        public string TemplateErrorText => IsCustom ? ValidateTemplate(_template) : string.Empty;

        /// <summary>Raised when the settings flyout asks to delete this custom column.</summary>
        public event EventHandler? RemoveRequested;

        /// <summary>
        /// Removes the the value.
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanRemove))]
        private void Remove()
        {
            RemoveRequested?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Determines whether remove.
        /// </summary>
        /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
        private bool CanRemove()
        {
            return IsCustom;
        }

        /// <summary>
        /// Performs to Setting.
        /// </summary>
        /// <returns>The node List Column Setting.</returns>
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

        /// <summary>
        /// Creates a custom.
        /// </summary>
        /// <param name="sequence">The sequence.</param>
        /// <param name="template">The template.</param>
        /// <returns>The resulting node List Column View Model.</returns>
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

        /// <summary>
        /// Performs placeholder Name Regex.
        /// </summary>
        /// <returns>The regex.</returns>
        [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.CultureInvariant)]
        private static partial Regex PlaceholderNameRegex();
    }

    /// <summary>
    /// One rendered cell of a fleet node list row. The cell keeps a reference to its column so header
    /// and rows share one live width: resizing the column updates every row without a rebuild.
    /// </summary>
    public sealed class NodeListCellViewModel
    {
        /// <summary>
        /// Initializes a new instance of the NodeListCellViewModel class.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="column">The column.</param>
        /// <param name="toolTip">The tool Tip.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        public NodeListCellViewModel(string text, NodeListColumnViewModel column, string toolTip = "")
        {
            Text = text;
            Column = column ?? throw new ArgumentNullException(nameof(column));
            ToolTip = toolTip;
        }

        /// <summary>
        /// Gets or sets the column.
        /// </summary>
        public NodeListColumnViewModel Column { get; }

        /// <summary>
        /// Gets or sets the text.
        /// </summary>
        public string Text { get; }

        /// <summary>
        /// Gets or sets the width.
        /// </summary>
        public double Width => Column.Width;

        /// <summary>
        /// Gets a value indicating whether right Aligned is active.
        /// </summary>
        public bool IsRightAligned => Column.IsRightAligned;

        /// <summary>
        /// Gets or sets the tool Tip.
        /// </summary>
        public string ToolTip { get; }
    }
}
