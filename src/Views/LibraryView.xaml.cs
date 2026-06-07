using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Isolate.Models;
using Isolate.ViewModels;
using Isolate.Views;

namespace Isolate.Views;

public partial class LibraryView : UserControl
{
    public LibraryView()
    {
        InitializeComponent();
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void OnCardTapped(object? sender, TappedEventArgs e)
    {
        if (sender is not Control control) return;
        if (control.DataContext is not TrackModel track) return;
        if (DataContext is not MainWindowViewModel vm) return;
        if (vm.PlayTrackCommand.CanExecute(track))
        {
            vm.PlayTrackCommand.Execute(track);
        }
    }

    private async void OnEditTrack(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is not Control control) return;
        if (control.DataContext is not TrackModel track) return;

        var vm = new EditTrackViewModel(track);
        var dialog = new EditTrackDialog(vm);
        var owner = this.VisualRoot as Window;
        if (owner is not null)
            await dialog.ShowDialog(owner);
    }

    private async void OnDeleteTrack(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is not Control control) return;
        if (control.DataContext is not TrackModel track) return;
        if (DataContext is not MainWindowViewModel vm) return;

        var owner = this.VisualRoot as Window;
        if (owner is null) return;

        var confirm = new ConfirmDialog(
            "Remove Track",
            $"Remove \"{track.Title}\" by {track.Artist} from your library?\n\nThe original file is kept on disk.");

        if (await confirm.ShowDialog<bool>(owner))
        {
            if (vm.DeleteTrackCommand.CanExecute(track))
                vm.DeleteTrackCommand.Execute(track);
        }
    }
}
