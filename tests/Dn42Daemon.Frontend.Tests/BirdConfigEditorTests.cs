using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Frontend.Controls;
using Dn42Daemon.Frontend.Views;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Contains unit tests for bird config editor.
    /// </summary>
    public sealed class BirdConfigEditorTests
    {
        /// <summary>
        /// Performs editor shows line numbers and diagnostics for missing semicolon.
        /// </summary>
        [AvaloniaFact]
        public void EditorShowsLineNumbersAndDiagnosticsForMissingSemicolon()
        {
            var editor = new BirdConfigEditor
            {
                Text = "protocol bgp test {\n    local as 4242420001\n}\n"
            };

            var window = new Window
            {
                Content = editor,
                Width = 900,
                Height = 500
            };

            window.Show();
            try
            {
                window.UpdateLayout();

                var textEditor = editor.GetVisualDescendants().OfType<TextEditor>().Single();
                Assert.True(textEditor.ShowLineNumbers);
                Assert.Contains("local as 4242420001", textEditor.Text);

                var status = editor.FindControl<TextBlock>("StatusText");
                Assert.NotNull(status);
                Assert.Equal("1 个错误", status!.Text);

                var diagnostics = editor.FindControl<ItemsControl>("DiagnosticsList");
                Assert.NotNull(diagnostics);
                var items = Assert.IsAssignableFrom<IEnumerable<BirdSyntaxDiagnostic>>(diagnostics!.ItemsSource);
                Assert.Single(items);
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// Performs editing the document pushes text back to the binding.
        /// </summary>
        [AvaloniaFact]
        public void EditingTheDocumentPushesTextBackToTheBinding()
        {
            var editor = new BirdConfigEditor
            {
                Text = "define A = 1;"
            };

            var window = new Window
            {
                Content = editor,
                Width = 900,
                Height = 500
            };

            window.Show();
            try
            {
                window.UpdateLayout();
                var textEditor = editor.GetVisualDescendants().OfType<TextEditor>().Single();
                textEditor.Document.Insert(textEditor.Document.TextLength, "\ndefine B = 2;");
                Dispatcher.UIThread.RunJobs();

                Assert.Contains("define B = 2;", editor.Text, StringComparison.Ordinal);
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// Performs ctrl space opens keyword completion.
        /// </summary>
        [AvaloniaFact]
        public void CtrlSpaceOpensKeywordCompletion()
        {
            var editor = new BirdConfigEditor
            {
                Text = "protocol bgp test {\n    local as 4242420001;\n}\n"
            };

            var window = new Window
            {
                Content = editor,
                Width = 900,
                Height = 500
            };

            window.Show();
            try
            {
                window.UpdateLayout();
                var textEditor = editor.GetVisualDescendants().OfType<TextEditor>().Single();
                textEditor.Focus();
                textEditor.TextArea.Caret.Offset = 0;
                editor.ShowKeywordCompletion();
                Dispatcher.UIThread.RunJobs();

                Assert.True(editor.IsCompletionOpen);
            }
            finally
            {
                editor.CloseCompletion();
                window.Close();
            }
        }

        /// <summary>
        /// Performs block editor binding pushes changes to view model.
        /// </summary>
        [AvaloniaFact]
        public void BlockEditorBindingPushesChangesToViewModel()
        {
            using var session = new FrontendTestSession();
            var main = session.CreateMainViewModel();
            var window = new MainWindow
            {
                DataContext = main
            };

            window.Show();
            try
            {
                main.ShowBlocksCommand.Execute(null);
                window.UpdateLayout();

                var configEditor = window.GetVisualDescendants().OfType<BirdConfigEditor>().Single();
                var textEditor = configEditor.GetVisualDescendants().OfType<TextEditor>().Single();
                textEditor.Document.Insert(textEditor.Document.TextLength, "\n# editor-integration-test\n");
                Dispatcher.UIThread.RunJobs();

                Assert.Contains("# editor-integration-test", main.Blocks.BlockEditor.Content, StringComparison.Ordinal);
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// Performs valid configuration reports syntax passed.
        /// </summary>
        [AvaloniaFact]
        public void ValidConfigurationReportsSyntaxPassed()
        {
            var editor = new BirdConfigEditor
            {
                Text = "define MY_NET = 172.20.0.0/24;\nprotocol bgp test {\n    local as 4242420001;\n}\n"
            };

            var window = new Window
            {
                Content = editor,
                Width = 900,
                Height = 500
            };

            window.Show();
            try
            {
                window.UpdateLayout();

                var status = editor.FindControl<TextBlock>("StatusText");
                Assert.NotNull(status);
                Assert.Equal("语法通过", status!.Text);
            }
            finally
            {
                window.Close();
            }
        }
    }
}
