using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dn42Daemon.Frontend.Services;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>Tests keyboard behavior in the owned SSH passphrase window.</summary>
public sealed class SshPassphraseDialogTests
{
    /// <summary>Checks that the prompt masks and clears its field through either keyboard path.</summary>
    /// <param name="submit">Whether to confirm with Enter or dismiss with Escape.</param>
    /// <returns>The keyboard workflow test.</returns>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task KeyboardCompletesTheOwnedMaskedPrompt(bool submit)
    {
        var owner = new Window();
        owner.Show();
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(2));
            var response = DialogService.PromptSshPassphraseAsync(owner, "test-node", deadline.Token);
            var dialog = Assert.Single(owner.OwnedWindows);
            Dispatcher.UIThread.RunJobs();
            dialog.UpdateLayout();
            var textbox = Assert.Single(dialog.GetVisualDescendants().OfType<TextBox>());
            Assert.Equal('●', textbox.PasswordChar);
            Assert.Contains(dialog.GetVisualDescendants().OfType<TextBlock>(), block =>
                block.Text?.Contains("test-node", StringComparison.Ordinal) == true);
            Assert.Same(textbox, dialog.FocusManager!.GetFocusedElement());

            dialog.KeyTextInput("test-passphrase");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("test-passphrase", textbox.Text);
            dialog.KeyPressQwerty(submit ? PhysicalKey.Enter : PhysicalKey.Escape, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(submit ? "test-passphrase" : null, await response.WaitAsync(deadline.Token));
            Assert.Equal(string.Empty, textbox.Text);
            Assert.False(dialog.IsVisible);
        }
        finally
        {
            owner.Close();
        }
    }
}
