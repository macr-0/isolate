using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Isolate.Services;
using Isolate.ViewModels;
using Isolate.Views;

namespace Isolate;

public partial class App : Application
{
    public static IsolateLibraryService     Library     { get; } = new();
    public static IsolateIngestionService   Encoder     { get; } = new();
    public static IsolateAudioEngine        Audio       { get; } = new();
    public static MusicBrainzService        MusicBrainz { get; } = new();
    public static OnlineLyricsService      OnlineLyrics { get; } = new();
    public static MetadataEnrichmentService Enrichment  { get; } = new(MusicBrainz, OnlineLyrics);

    static App()
    {
        Encoder.EnrichTrackAsync = (track, ct) => Enrichment.EnrichAsync(track, ct);
    }

    public static string LogPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Isolate", "isolate.log");

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            try { File.AppendAllText(LogPath, $"[CRASH {DateTime.Now:HH:mm:ss}] {e.ExceptionObject}\n\n"); } catch { }
        };
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var mainWindow = new MainWindow
            {
                DataContext = new MainWindowViewModel(Encoder, Library, Audio),
            };
            desktop.MainWindow = mainWindow;
            mainWindow.Loaded += (_, _) =>
            {
                try
                {
                    Audio.TryInit();
                    File.AppendAllText(LogPath, $"[{DateTime.Now:HH:mm:ss}] Audio init: ok={Audio.IsInitialized} err={Audio.InitError}\n");
                    if (Audio.InitError is { } initErr && mainWindow.DataContext is MainWindowViewModel vm)
                    {
                        vm.StatusText    = initErr;
                        vm.StatusVisible = true;
                    }
                    _ = Library.LoadIndexAsync();
                }
                catch (Exception ex)
                {
                    File.AppendAllText(LogPath, $"[{DateTime.Now:HH:mm:ss}] Loaded handler crash: {ex}\n");
                }
            };

            desktop.Exit += (_, _) =>
            {
                try { Audio.Dispose(); } catch (Exception ex) { File.AppendAllText(LogPath, $"Exit Audio dispose: {ex.Message}\n"); }
                try { Encoder.DisposeAsync().GetAwaiter().GetResult(); } catch (Exception ex) { File.AppendAllText(LogPath, $"Exit Encoder dispose: {ex.Message}\n"); }
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
