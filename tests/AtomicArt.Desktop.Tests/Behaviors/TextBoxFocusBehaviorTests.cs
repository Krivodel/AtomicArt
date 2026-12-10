using Avalonia.Controls;
using Avalonia.Threading;
using FluentAssertions;
using Xunit;

using AtomicArt.Desktop.Behaviors;
using AtomicArt.Desktop.Tests.Common;

namespace AtomicArt.Desktop.Tests.Behaviors;

public sealed class TextBoxFocusBehaviorTests : DesktopControlTestBase
{
    [Fact]
    public async Task RequestFocus_WhenAnotherWindowIsActive_KeepsFocusInThatWindow()
    {
        await DispatchAsync(() =>
        {
            TextBox prompt = new();
            TextBoxFocusBehavior.SetAutoFocus(prompt, true);
            Window atomic = Show(prompt);
            TextBox viewerInput = new();
            Window viewer = Show(viewerInput);

            try
            {
                atomic.Hide();
                atomic.ShowActivated = false;
                atomic.Show();
                viewer.Activate();
                viewerInput.Focus();
                TextBoxFocusBehavior.RequestFocus(prompt);
                Dispatcher.UIThread.RunJobs();

                atomic.IsActive.Should().BeFalse();
                viewer.IsActive.Should().BeTrue();
                viewerInput.IsFocused.Should().BeTrue();
                prompt.IsFocused.Should().BeFalse();
            }
            finally
            {
                viewer.Close();
                atomic.Close();
            }
        });
    }

    [Fact]
    public async Task RequestFocus_WhenItsWindowIsActive_FocusesPrompt()
    {
        await DispatchAsync(() =>
        {
            TextBox prompt = new();
            TextBoxFocusBehavior.SetAutoFocus(prompt, true);
            Window atomic = Show(prompt);

            try
            {
                atomic.Activate();
                TextBoxFocusBehavior.RequestFocus(prompt);
                Dispatcher.UIThread.RunJobs();

                prompt.IsFocused.Should().BeTrue();
            }
            finally
            {
                atomic.Close();
            }
        });
    }
}
