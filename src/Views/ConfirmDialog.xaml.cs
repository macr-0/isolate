using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Isolate.Views;

public partial class ConfirmDialog : Window
{
    public string Message { get; set; } = "";

    public ConfirmDialog()
    {
        InitializeComponent();
    }

    public ConfirmDialog(string title, string message) : this()
    {
        Title = title;
        Message = message;
        DataContext = this;
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void OnConfirm(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Close(true);
    }

    private void OnCancel(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Close(false);
    }
}
