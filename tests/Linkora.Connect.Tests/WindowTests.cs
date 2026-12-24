using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Linkora.Local;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(Linkora.Connect.Tests.TestAppBuilder))]

namespace Linkora.Connect.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
public sealed class WindowTests
{
    [AvaloniaFact]
    public async Task ShowsBrandedWindowAndEnablesRunOnlyAfterChoosingAProject()
    {
        using var folder = new TestFolder(); folder.Write("index.html", "<h1>Hello Linkora</h1>");
        var window = new MainWindow(initializeSession: false);
        try
        {
            window.Show();
            Assert.Equal("Linkora Connect", window.Title);
            Assert.False(window.FindControl<Button>("RunButton")!.IsEnabled);
            window.SelectProject(folder.Path);
            Assert.True(window.FindControl<Button>("RunButton")!.IsEnabled);
            Assert.Equal("8080", window.FindControl<TextBox>("PortBox")!.Text);
            Assert.False(window.FindControl<Button>("PublishButton")!.IsEnabled);
            var screenshot = Environment.GetEnvironmentVariable("LINKORA_TEST_SCREENSHOT");
            if (screenshot is not null)
            {
                using var bitmap = window.CaptureRenderedFrame();
                Assert.NotNull(bitmap); bitmap.Save(screenshot, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            }
        }
        finally { await window.DisposeAsync(); window.Close(); }
    }
    [AvaloniaFact]
    public async Task NavigationSeparatesProjectPublishingAndSettings()
    {
        var window = new MainWindow(initializeSession: false);
        try
        {
            window.Show();
            window.FindControl<Button>("PublishNav")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(window.FindControl<StackPanel>("PublishPage")!.IsVisible);
            Assert.False(window.FindControl<StackPanel>("RunPage")!.IsVisible);
            window.FindControl<Button>("ActivityNav")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(window.FindControl<StackPanel>("SettingsPage")!.IsVisible);
        }
        finally { await window.DisposeAsync(); window.Close(); }
    }
}
