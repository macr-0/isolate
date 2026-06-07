using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Isolate.ViewModels;

namespace Isolate.Views;

public partial class EditTrackDialog : Window
{
    private readonly EditTrackViewModel _vm = null!;

    public EditTrackDialog()
    {
        InitializeComponent();
    }

    public EditTrackDialog(EditTrackViewModel vm) : this()
    {
        _vm = vm;
        DataContext = vm;
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void OnSave(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        _vm.SaveToTrack();
        Close(true);
    }

    private void OnCancel(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Close(false);
    }

    private async void OnBrowseAlbumArt(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null) return;

        var result = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select Album Art",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Images") { Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp" } },
            },
        });

        if (result is { Count: > 0 })
        {
            var path = result[0].TryGetLocalPath();
            if (path is not null)
                _vm.AlbumArtPath = path;
        }
    }

    private void OnClearAlbumArt(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        _vm.AlbumArtBytes = null;
    }
}
