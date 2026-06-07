using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Isolate.ViewModels;

namespace Isolate.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragEnterEvent, OnWindowDragEnter);
        AddHandler(DragDrop.DragOverEvent,  OnWindowDragOver);
        AddHandler(DragDrop.DragLeaveEvent, OnWindowDragLeave);
        AddHandler(DragDrop.DropEvent,      OnWindowDrop);

        KeyDown += OnWindowKeyDown;
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private MainWindowViewModel? Vm => DataContext as MainWindowViewModel;

    private void OnWindowDragEnter(object? sender, DragEventArgs e)
    {
        UpdateDragEffects(e);
        if (e.DragEffects != DragDropEffects.None)
        {
            if (Vm is not null) Vm.DropOverlayVisible = true;
        }
    }

    private void OnWindowDragOver(object? sender, DragEventArgs e) => UpdateDragEffects(e);

    private void OnWindowDragLeave(object? sender, DragEventArgs e)
    {
        if (Vm is not null) Vm.DropOverlayVisible = false;
    }

    private async void OnWindowDrop(object? sender, DragEventArgs e)
    {
        if (Vm is not null) Vm.DropOverlayVisible = false;

        var files = e.Data.Contains(DataFormats.Files)
            ? e.Data.GetFiles()?.Select(f => f.Path.LocalPath).ToArray()
            : null;
        if (files is null || files.Length == 0) return;

        await Vm!.IngestFilesAsync(files);
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (Vm?.Player is not { } player) return;
        if (!player.ShowLyrics || !player.HasSyncedLyrics) return;

        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        if (!ctrl) return;

        int delta = shift ? 500 : 100;
        switch (e.Key)
        {
            case Key.Left:
                player.AdjustLyricsOffsetCommand.Execute(-delta);
                e.Handled = true;
                break;
            case Key.Right:
                player.AdjustLyricsOffsetCommand.Execute(delta);
                e.Handled = true;
                break;
        }
    }

    private static void UpdateDragEffects(DragEventArgs e)
    {
        e.DragEffects = e.Data.Contains(DataFormats.Files)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
    }
}
