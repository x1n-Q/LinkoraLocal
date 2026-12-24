using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Linkora.Local;
using Xunit;

namespace Linkora.Connect.Tests;

public sealed class ModeTests
{
    [AvaloniaFact]
    public async Task SimpleModeStartsWithoutRunnerControls()
    {
        var window = new MainWindow(initializeSession: false, runnerMode: false);
        try
        {
            window.Show();
            Assert.False(window.FindControl<Border>("RunnerCard")!.IsVisible);
            Assert.True(window.FindControl<StackPanel>("LocalAppsResults")!.IsVisible);
            Assert.Contains("localhost", window.FindControl<TextBlock>("PageTitle")!.Text);
            Assert.Contains("selected", window.FindControl<Button>("SimpleModeButton")!.Classes);
        }
        finally { await window.DisposeAsync(); window.Close(); }
    }
    [AvaloniaFact]
    public async Task ModesSwitchWithoutDuplicatingPublishOrSettings()
    {
        var window = new MainWindow(initializeSession: false, runnerMode: false);
        try
        {
            window.Show(); window.SetMode(true);
            Assert.True(window.FindControl<Border>("RunnerCard")!.IsVisible);
            Assert.False(window.FindControl<StackPanel>("LocalAppsResults")!.IsVisible);
            Assert.Equal("Project runner", window.FindControl<Button>("ProjectNav")!.Content);
            window.FindControl<Button>("PublishNav")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(window.FindControl<StackPanel>("PublishPage")!.IsVisible);
            window.SetMode(false);
            Assert.True(window.FindControl<StackPanel>("RunPage")!.IsVisible);
            Assert.False(window.FindControl<StackPanel>("PublishPage")!.IsVisible);
        }
        finally { await window.DisposeAsync(); window.Close(); }
    }
    [AvaloniaFact]
    public async Task SelectingLocalAppUsesItsActualUrl()
    {
        var window = new MainWindow(initializeSession: false, runnerMode: false);
        try
        {
            window.Show();
            var list = window.FindControl<ListBox>("LocalAppsList")!;
            var items = Assert.IsType<ObservableCollection<LocalService>>(list.ItemsSource);
            items.Add(new LocalService(5173, 0, "node", "My Vite app", "http"));
            items.Add(new LocalService(8443, 0, "dotnet", "My HTTPS app", "https"));
            list.SelectedIndex = 1;
            Assert.Equal("https://127.0.0.1:8443", window.FindControl<TextBox>("LocalUrlBox")!.Text);
            Assert.False(window.FindControl<Button>("PublishButton")!.IsEnabled);
        }
        finally { await window.DisposeAsync(); window.Close(); }
    }
    [AvaloniaFact]
    public async Task NavigationTextStaysCreamWhileHoveredPressedAndSelected()
    {
        var window = new MainWindow(initializeSession: false, runnerMode: false);
        try
        {
            window.Show();
            foreach (var name in new[] { "ProjectNav", "PublishNav", "ActivityNav" })
            {
                var button = window.FindControl<Button>(name)!;
                var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
                window.MouseMove(point, RawInputModifiers.None);
                window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
                var presenter = button.GetVisualDescendants().OfType<ContentPresenter>().First(x => x.Name == "PART_ContentPresenter");
                Assert.True(button.IsPressed);
                var foreground = Assert.IsAssignableFrom<ISolidColorBrush>(presenter.Foreground).Color;
                Assert.InRange(foreground.R, (byte)240, (byte)255);
                Assert.InRange(foreground.G, (byte)235, (byte)255);
                Assert.InRange(foreground.B, (byte)230, (byte)255);
                Assert.NotEqual(Color.Parse("#000000"), Assert.IsAssignableFrom<ISolidColorBrush>(presenter.Background).Color);
                window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
            }
        }
        finally { await window.DisposeAsync(); window.Close(); }
    }
    [AvaloniaFact]
    public async Task SelectedModeTextStaysReadableWhilePressed()
    {
        var window = new MainWindow(initializeSession: false, runnerMode: false);
        try
        {
            window.Show();
            var button = window.FindControl<Button>("SimpleModeButton")!;
            var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
            window.MouseMove(point, RawInputModifiers.None); window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
            var presenter = button.GetVisualDescendants().OfType<ContentPresenter>().First(x => x.Name == "PART_ContentPresenter");
            Assert.Equal(Color.Parse("#FFFDF7"), Assert.IsAssignableFrom<ISolidColorBrush>(presenter.Foreground).Color);
            Assert.Equal(Color.Parse("#5D2B30"), Assert.IsAssignableFrom<ISolidColorBrush>(presenter.Background).Color);
            // Move off before release so this test does not persist the user's mode preference.
            window.MouseMove(new Point(5,5), RawInputModifiers.None); window.MouseUp(new Point(5,5), MouseButton.Left, RawInputModifiers.None);
        }
        finally { await window.DisposeAsync(); window.Close(); }
    }
    [AvaloniaFact]
    public async Task RunnerStartsAndStopsARealProjectThroughTheWindow()
    {
        using var folder = new TestFolder();
        folder.Write("package.json", """{"scripts":{"dev":"node server.js"}}""");
        folder.Write("server.js", "require('node:http').createServer((q,s)=>s.end('GUI runner OK')).listen(Number(process.env.PORT),'127.0.0.1');");
        var window = new MainWindow(initializeSession: false, runnerMode: true);
        var port = ProjectTests.FreePort();
        try
        {
            window.Show(); window.SelectProject(folder.Path);
            window.FindControl<TextBox>("PortBox")!.Text = port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            window.FindControl<Button>("RunButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await ProjectTests.WaitUntil(async () => await ProjectTests.ResponseContains(port, "GUI runner OK"));
            Assert.True(window.FindControl<Button>("StopProjectButton")!.IsEnabled);
            window.SetMode(false);
            Assert.True(window.FindControl<Border>("ActiveRunnerNotice")!.IsVisible);
            Assert.True(await ProjectTests.ResponseContains(port, "GUI runner OK"));
            window.SetMode(true);
            window.FindControl<Button>("StopProjectButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await ProjectTests.WaitUntil(async () => !await ProjectTests.ResponseContains(port, "GUI runner OK"));
            await ProjectTests.WaitUntil(() => Task.FromResult(window.FindControl<Button>("RunButton")!.IsEnabled));
        }
        finally { await window.DisposeAsync(); window.Close(); }
    }
}
