using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using Isolate.Models;
using Isolate.Services;

namespace Isolate.ViewModels;

public sealed class EditTrackViewModel : ViewModelBase
{
    private readonly TrackModel _track;

    private string _title       = string.Empty;
    private string _artist      = string.Empty;
    private string _album       = string.Empty;
    private string _albumArtist = string.Empty;
    private string _genre       = string.Empty;
    private int?   _year;
    private int?   _trackNumber;
    private byte[]? _albumArtBytes;
    private string? _albumArtPath;

    public EditTrackViewModel(TrackModel track)
    {
        _track = track;
        LoadFromTrack();
    }

    public string Title
    {
        get => _title;
        set => SetField(ref _title, value ?? string.Empty);
    }

    public string Artist
    {
        get => _artist;
        set => SetField(ref _artist, value ?? string.Empty);
    }

    public string Album
    {
        get => _album;
        set => SetField(ref _album, value ?? string.Empty);
    }

    public string AlbumArtist
    {
        get => _albumArtist;
        set => SetField(ref _albumArtist, value ?? string.Empty);
    }

    public string Genre
    {
        get => _genre;
        set => SetField(ref _genre, value ?? string.Empty);
    }

    public int? Year
    {
        get => _year;
        set => SetField(ref _year, value);
    }

    public int? TrackNumber
    {
        get => _trackNumber;
        set => SetField(ref _trackNumber, value);
    }

    public string? AlbumArtPath
    {
        get => _albumArtPath;
        set
        {
            if (SetField(ref _albumArtPath, value) && !string.IsNullOrWhiteSpace(value))
            {
                try
                {
                    AlbumArtBytes = File.ReadAllBytes(value);
                    OnPropertyChanged(nameof(AlbumArtBytes));
                }
                catch { }
            }
        }
    }

    public byte[]? AlbumArtBytes
    {
        get => _albumArtBytes;
        set => SetField(ref _albumArtBytes, value);
    }

    public RelayCommand SaveCommand { get; } = new RelayCommand(_ => { });
    public RelayCommand CancelCommand { get; } = new RelayCommand(_ => { });

    public void LoadFromTrack()
    {
        Title       = _track.Title;
        Artist      = _track.Artist;
        Album       = _track.Album;
        AlbumArtist = _track.AlbumArtist;
        Genre       = _track.Genre;
        Year        = _track.Year;
        TrackNumber = _track.TrackNumber;
        AlbumArtBytes = _track.AlbumArtBytes;
    }

    public void SaveToTrack()
    {
        _track.Title       = Title;
        _track.Artist      = Artist;
        _track.Album       = Album;
        _track.AlbumArtist = AlbumArtist;
        _track.Genre       = Genre;
        _track.Year        = Year;
        _track.TrackNumber = TrackNumber;
        _track.AlbumArtBytes = AlbumArtBytes;

        // Save enriched metadata back to the file.
        IsolateFlacMetadataWriter.Apply(_track.FilePath, _track);
    }
}
