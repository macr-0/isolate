using System;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Isolate.Services;

namespace Isolate.Views;

public partial class PlayerBar : UserControl
{
    private readonly IsolateAudioEngine    _engine;
    private readonly DispatcherTimer       _timer;

    public PlayerBar()
    {
        _engine = App.Audio;

        InitializeComponent();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        _timer.Tick += (_, _) => _engine.Tick();
        _timer.Start();
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);
}
