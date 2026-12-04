using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Indentation;
using Dn42Daemon.Core.Bird;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Dn42Daemon.Frontend.Controls;

/// <summary>
/// Represents bird Config Editor.
/// </summary>
public partial class BirdConfigEditor : UserControl
{
    /// <summary>
    /// Stores the text Property.
    /// </summary>
    public static readonly StyledProperty<string> TextProperty =
        AvaloniaProperty.Register<BirdConfigEditor, string>(
            nameof(Text),
            string.Empty,
            defaultBindingMode: BindingMode.TwoWay);

    /// <summary>
    /// Backing field that stores the colorizer.
    /// </summary>
    private readonly BirdConfigColorizer _colorizer = new();
    /// <summary>
    /// Backing field that stores the analysis Timer.
    /// </summary>
    private readonly DispatcherTimer _analysisTimer;
    /// <summary>
    /// Backing field that stores the analysis.
    /// </summary>
    private BirdSyntaxResult _analysis = new();
    /// <summary>
    /// Backing field that stores the completion Window.
    /// </summary>
    private CompletionWindow? _completionWindow;
    /// <summary>
    /// Backing field that stores the updating From Property.
    /// </summary>
    private bool _updatingFromProperty;
    /// <summary>
    /// Backing field that stores the updating From Editor.
    /// </summary>
    private bool _updatingFromEditor;

    /// <summary>
    /// Initializes a new instance of the BirdConfigEditor class.
    /// </summary>
    public BirdConfigEditor()
    {
        InitializeComponent();

        _analysisTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(220)
        };
        _analysisTimer.Tick += OnAnalysisTimerTick;

        Editor.TextChanged += OnEditorTextChanged;
        Editor.TextArea.Caret.PositionChanged += OnCaretPositionChanged;
        Editor.TextArea.TextEntered += OnTextEntered;
        Editor.TextArea.AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        Editor.TextArea.TextView.LineTransformers.Add(_colorizer);
        Editor.TextArea.IndentationStrategy = new DefaultIndentationStrategy();
        Editor.Options.EnableHyperlinks = false;
        Editor.Options.EnableEmailHyperlinks = false;
        Editor.Options.HighlightCurrentLine = true;
        Editor.Options.ConvertTabsToSpaces = true;
        Editor.Options.IndentationSize = 4;
        Editor.Options.AllowScrollBelowDocument = true;

        ActualThemeVariantChanged += OnActualThemeVariantChanged;
        _colorizer.RefreshBrushes();
        ApplyText(Text);
        UpdateCaretLabel();
    }

    /// <summary>Identifies the optional one-based line to focus when the control loads.</summary>
    public static readonly StyledProperty<int?> InitialLineProperty =
        AvaloniaProperty.Register<BirdConfigEditor, int?>(nameof(InitialLine));

    /// <summary>Gets or sets the optional one-based line to focus on load.</summary>
    public int? InitialLine
    {
        get => GetValue(InitialLineProperty);
        set => SetValue(InitialLineProperty, value);
    }

    /// <summary>Identifies the one-based column to focus on the initial line.</summary>
    public static readonly StyledProperty<int> InitialColumnProperty =
        AvaloniaProperty.Register<BirdConfigEditor, int>(nameof(InitialColumn), 1);

    /// <summary>Gets or sets the one-based column to focus on the initial line.</summary>
    public int InitialColumn
    {
        get => GetValue(InitialColumnProperty);
        set => SetValue(InitialColumnProperty, value);
    }

    /// <summary>Identifies the property controlling placeholder masking for template syntax checks.</summary>
    public static readonly StyledProperty<bool> MaskPlaceholdersProperty =
        AvaloniaProperty.Register<BirdConfigEditor, bool>(nameof(MaskPlaceholders));

    /// <summary>Gets or sets whether to substitute symbolic positions before syntax checks.</summary>
    public bool MaskPlaceholders
    {
        get => GetValue(MaskPlaceholdersProperty);
        set => SetValue(MaskPlaceholdersProperty, value);
    }

    /// <summary>
    /// Gets or sets the text.
    /// </summary>
    public string Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>
    /// Gets a value indicating whether completion Open is active.
    /// </summary>
    public bool IsCompletionOpen => _completionWindow is not null;

    /// <summary>
    /// Shows the keyword Completion.
    /// </summary>
    public void ShowKeywordCompletion()
    {
        OpenCompletion(forceAll: true);
    }

    /// <summary>
    /// Closes the completion.
    /// </summary>
    public void CloseCompletion()
    {
        _completionWindow?.Hide();
    }

    /// <summary>Focuses the requested source line after the editor has loaded its document.</summary>
    /// <param name="e">The loaded event arguments.</param>
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (InitialLine is > 0 and var line)
        {
            MoveCaretTo(line, InitialColumn);
        }
    }

    /// <summary>
    /// Handles the property Changed event or notification.
    /// </summary>
    /// <param name="change">The change.</param>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty && !_updatingFromEditor)
        {
            ApplyText(change.NewValue as string ?? string.Empty);
        }
    }

    /// <summary>
    /// Applies the text.
    /// </summary>
    /// <param name="text">The text.</param>
    private void ApplyText(string text)
    {
        if (string.Equals(Editor.Text, text, StringComparison.Ordinal))
        {
            return;
        }

        _completionWindow?.Hide();
        _updatingFromProperty = true;
        try
        {
            Editor.Text = text;
            Editor.TextArea.Caret.Offset = 0;
        }
        finally
        {
            _updatingFromProperty = false;
        }

        ScheduleAnalysis(immediate: true);
    }

    /// <summary>
    /// Handles the editor Text Changed event or notification.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The event arguments.</param>
    private void OnEditorTextChanged(object? sender, EventArgs e)
    {
        if (_updatingFromProperty)
        {
            return;
        }

        _updatingFromEditor = true;
        try
        {
            SetCurrentValue(TextProperty, Editor.Text);
        }
        finally
        {
            _updatingFromEditor = false;
        }

        ScheduleAnalysis(immediate: false);
        UpdateCaretLabel();
    }

    /// <summary>
    /// Performs schedule Analysis.
    /// </summary>
    /// <param name="immediate">Whether immediate should be applied.</param>
    private void ScheduleAnalysis(bool immediate)
    {
        _analysisTimer.Stop();
        if (immediate)
        {
            RunAnalysis();
        }
        else
        {
            _analysisTimer.Start();
        }
    }

    /// <summary>
    /// Handles the analysis Timer Tick event or notification.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The event arguments.</param>
    private void OnAnalysisTimerTick(object? sender, EventArgs e)
    {
        _analysisTimer.Stop();
        RunAnalysis();
    }

    /// <summary>
    /// Performs run Analysis.
    /// </summary>
    private void RunAnalysis()
    {
        var text = Editor.Text ?? string.Empty;
        _analysis = BirdConfigSyntaxChecker.Analyze(MaskPlaceholders ? BirdVariableRenderer.MaskForSyntaxCheck(text) : text);
        _colorizer.UpdateAnalysis(_analysis.Tokens, _analysis.Diagnostics);
        Editor.TextArea.TextView.Redraw();

        DiagnosticsList.ItemsSource = _analysis.Diagnostics;
        if (_analysis.Diagnostics.Count == 0)
        {
            DiagnosticsHost.IsVisible = false;
        }

        UpdateStatus();
    }

    /// <summary>
    /// Updates the status.
    /// </summary>
    private void UpdateStatus()
    {
        var errors = _analysis.ErrorCount;
        var warnings = _analysis.WarningCount;

        SetClass(StatusChip, "success", errors == 0 && warnings == 0);
        SetClass(StatusChip, "warning", errors == 0 && warnings > 0);
        SetClass(StatusChip, "danger", errors > 0);
        SetClass(StatusChip, "neutral", errors == 0 && warnings == 0 && _analysis.Diagnostics.Count == 0);

        StatusText.Text = errors > 0
            ? $"{errors} 个错误"
            : warnings > 0
                ? $"{warnings} 个警告"
                : "语法通过";
    }

    /// <summary>
    /// Sets the class.
    /// </summary>
    /// <param name="control">The control.</param>
    /// <param name="name">The name to use.</param>
    /// <param name="enabled">Whether enabled should be applied.</param>
    private static void SetClass(Control control, string name, bool enabled)
    {
        if (enabled)
        {
            if (!control.Classes.Contains(name))
            {
                control.Classes.Add(name);
            }
        }
        else
        {
            control.Classes.Remove(name);
        }
    }

    /// <summary>
    /// Updates the caret Label.
    /// </summary>
    private void UpdateCaretLabel()
    {
        var caret = Editor.TextArea.Caret;
        LineColumnText.Text = $"行 {caret.Line}，列 {caret.Column}";
    }

    /// <summary>
    /// Handles the caret Position Changed event or notification.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The event arguments.</param>
    private void OnCaretPositionChanged(object? sender, EventArgs e)
    {
        UpdateCaretLabel();
    }

    /// <summary>
    /// Handles the key Down event or notification.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The event arguments.</param>
    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            OpenCompletion(forceAll: true);
            e.Handled = true;
        }
    }

    /// <summary>
    /// Handles the text Entered event or notification.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The event arguments.</param>
    private void OnTextEntered(object? sender, TextInputEventArgs e)
    {
        if (_completionWindow is { IsVisible: true } || string.IsNullOrEmpty(e.Text))
        {
            return;
        }

        var character = e.Text[^1];
        if (!char.IsLetterOrDigit(character) && character != '_')
        {
            return;
        }

        if (IsInCommentOrString(Editor.TextArea.Caret.Offset))
        {
            return;
        }

        OpenCompletion(forceAll: false);
    }

    /// <summary>
    /// Handles the keyword Click event or notification.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The event arguments.</param>
    private void OnKeywordClick(object? sender, RoutedEventArgs e)
    {
        ShowKeywordCompletion();
    }

    /// <summary>
    /// Handles the check Click event or notification.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The event arguments.</param>
    private void OnCheckClick(object? sender, RoutedEventArgs e)
    {
        RunAnalysis();
        DiagnosticsHost.IsVisible = _analysis.Diagnostics.Count > 0;
    }

    /// <summary>
    /// Handles the status Click event or notification.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The event arguments.</param>
    private void OnStatusClick(object? sender, RoutedEventArgs e)
    {
        DiagnosticsHost.IsVisible = !DiagnosticsHost.IsVisible && _analysis.Diagnostics.Count > 0;
    }

    /// <summary>
    /// Handles the close Diagnostics Click event or notification.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The event arguments.</param>
    private void OnCloseDiagnosticsClick(object? sender, RoutedEventArgs e)
    {
        DiagnosticsHost.IsVisible = false;
    }

    /// <summary>
    /// Handles the diagnostic Click event or notification.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The event arguments.</param>
    private void OnDiagnosticClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: BirdSyntaxDiagnostic diagnostic })
        {
            DiagnosticsHost.IsVisible = false;
            MoveCaretTo(diagnostic.Line, diagnostic.Column);
        }
    }

    /// <summary>Focuses the editor and scrolls the requested caret position into view.</summary>
    /// <param name="line">The one-based line, clamped to the current document.</param>
    /// <param name="column">The one-based column, clamped to the target line.</param>
    private void MoveCaretTo(int line, int column)
    {
        if (Editor.Document is not { } document)
        {
            return;
        }

        var target = document.GetLineByNumber(Math.Clamp(line, 1, document.LineCount));
        var targetColumn = Math.Clamp(column, 1, target.Length + 1);
        Editor.TextArea.Caret.Offset = document.GetOffset(target.LineNumber, targetColumn);
        Editor.TextArea.Focus();
        Editor.TextArea.Caret.BringCaretToView();
    }

    /// <summary>
    /// Opens the completion.
    /// </summary>
    /// <param name="forceAll">Whether force All should be applied.</param>
    private void OpenCompletion(bool forceAll)
    {
        if (_completionWindow is { IsVisible: true })
        {
            return;
        }

        var caretOffset = Editor.TextArea.Caret.Offset;
        if (IsInCommentOrString(caretOffset))
        {
            return;
        }

        Editor.Focus();

        var prefixStart = caretOffset;
        while (prefixStart > 0)
        {
            var character = Editor.Document.GetCharAt(prefixStart - 1);
            if (!char.IsLetterOrDigit(character) && character != '_')
            {
                break;
            }

            prefixStart--;
        }

        var prefix = Editor.Document.GetText(prefixStart, caretOffset - prefixStart);
        if (!forceAll && prefix.Length < 2)
        {
            return;
        }

        var query = forceAll ? string.Empty : prefix;
        var items = new List<BirdCompletionItem>(BirdKeywordCatalog.FindCompletions(query, 80));
        foreach (var symbol in _analysis.Symbols)
        {
            if (!forceAll && !symbol.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (items.Any(item => string.Equals(item.Label, symbol.Name, StringComparison.Ordinal)))
            {
                continue;
            }

            items.Add(new BirdCompletionItem
            {
                Label = symbol.Name,
                InsertText = symbol.Name,
                Kind = BirdCompletionKind.Symbol,
                Detail = SymbolDetail(symbol.Kind)
            });
        }

        if (items.Count == 0)
        {
            return;
        }

        var window = new CompletionWindow(Editor.TextArea)
        {
            StartOffset = prefixStart,
            EndOffset = caretOffset,
            CloseWhenCaretAtBeginning = true
        };

        foreach (var item in items)
        {
            window.CompletionList.CompletionData.Add(new BirdCompletionData(item));
        }

        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_completionWindow, window))
            {
                _completionWindow = null;
            }
        };

        _completionWindow = window;
        window.Show();
    }

    /// <summary>
    /// Performs symbol Detail.
    /// </summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The string.</returns>
    private static string SymbolDetail(BirdSymbolKind kind)
    {
        return kind switch
        {
            BirdSymbolKind.Define => "本文档 define 常量",
            BirdSymbolKind.Function => "本文档 function",
            BirdSymbolKind.Filter => "本文档 filter",
            BirdSymbolKind.Protocol => "本文档 protocol",
            BirdSymbolKind.Template => "本文档 template",
            BirdSymbolKind.Table => "本文档 table",
            BirdSymbolKind.Roa => "本文档 roa",
            BirdSymbolKind.Rpki => "本文档 rpki",
            _ => "文档符号"
        };
    }

    /// <summary>
    /// Determines whether in Comment Or String.
    /// </summary>
    /// <param name="offset">The offset.</param>
    /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
    private bool IsInCommentOrString(int offset)
    {
        if (Editor.Document is not { } document || document.TextLength == 0)
        {
            return false;
        }

        var safeOffset = Math.Clamp(offset, 0, document.TextLength);
        var line = document.GetLineByOffset(safeOffset);
        var lineText = document.GetText(line.Offset, safeOffset - line.Offset);
        var inString = false;
        var escaped = false;
        foreach (var character in lineText)
        {
            if (inString)
            {
                if (escaped)
                {
                    escaped = false;
                }
                else if (character == '\\')
                {
                    escaped = true;
                }
                else if (character == '"')
                {
                    inString = false;
                }

                continue;
            }

            if (character == '#')
            {
                return true;
            }

            if (character == '"')
            {
                inString = true;
            }
        }

        return inString;
    }

    /// <summary>
    /// Handles the actual Theme Variant Changed event or notification.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The event arguments.</param>
    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        _colorizer.RefreshBrushes();
        Editor.TextArea.TextView.Redraw();
    }
}
