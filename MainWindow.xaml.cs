using Microsoft.Win32;
using RhythmDesktop.Models;
using RhythmDesktop.Services;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TagLib;

namespace RhythmDesktop;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<SongItem> songs = new();
    private readonly AudioPlayer player = new();
    private readonly List<Slider> eqSliders = new();
    private SongItem? Current => SongsGrid.SelectedItem as SongItem;

    public MainWindow()
    {
        InitializeComponent();
        SongsGrid.ItemsSource = songs;
        player.PlaybackStopped += OnPlaybackStopped;
        BuildEqualizer();
    }

    private void BuildEqualizer()
    {
        string[] labels = { "31", "62", "125", "250", "500", "1k", "2k", "4k", "8k", "16k" };
        for (int i = 0; i < 10; i++)
        {
            var panel = new StackPanel { Margin = new Thickness(4), VerticalAlignment = VerticalAlignment.Center };
            var value = new TextBlock { Text = "0 dB", HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0,0,0,8) };
            var slider = new Slider { Minimum = -12, Maximum = 12, Value = 0, Height = 190,
                Orientation = Orientation.Vertical, TickFrequency = 1, IsSnapToTickEnabled = false };
            int band = i;
            slider.ValueChanged += (_, e) =>
            {
                player.SetEqualizerGain(band, (float)e.NewValue);
                value.Text = $"{e.NewValue:0.0} dB";
            };
            panel.Children.Add(value);
            panel.Children.Add(slider);
            panel.Children.Add(new TextBlock { Text = labels[i], HorizontalAlignment = System.Windows.HorizontalAlignment.Center, Margin = new Thickness(0,8,0,0) });
            EqPanel.Children.Add(panel);
            eqSliders.Add(slider);
        }
    }

    private void AddMusic_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Añadir archivos de música", Multiselect = true,
            Filter = "Archivos de audio|*.mp3;*.wav;*.aiff;*.aif;*.wma;*.flac;*.opus;*.ogg;*.oga;*.m4a;*.aac;*.mp4;*.ape;*.alac;*.wv;*.ac3;*.dts;*.amr;*.aifc|Todos los archivos|*.*" };
        if (dialog.ShowDialog() != true) return;
        foreach (var path in dialog.FileNames)
        {
            if (songs.Any(s => string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase))) continue;
            try
            {
                var tagFile = TagLib.File.Create(path);
                var duration = tagFile.Properties.Duration;
                songs.Add(new SongItem { Path = path,
                    Title = string.IsNullOrWhiteSpace(tagFile.Tag.Title) ? System.IO.Path.GetFileNameWithoutExtension(path) : tagFile.Tag.Title,
                    Artist = string.Join(", ", tagFile.Tag.Performers ?? Array.Empty<string>()),
                    Album = tagFile.Tag.Album ?? "",
                    Duration = duration.ToString(@"m\:ss") });
            }
            catch
            {
                // Import the file even when TagLib cannot read its tags.
                // FFmpeg is responsible for decoding; metadata is optional.
                songs.Add(new SongItem
                {
                    Path = path,
                    Title = System.IO.Path.GetFileNameWithoutExtension(path),
                    Artist = "",
                    Album = "",
                    Duration = ""
                });
            }
        }
    }

    private void SongsGrid_DoubleClick(object sender, MouseButtonEventArgs e) => PlaySelected();
    private void Play_Click(object sender, RoutedEventArgs e) => PlaySelected();
    private void PlaySelected()
    {
        if (Current is null) { MessageBox.Show("Selecciona una canci?n primero."); return; }
        PlaySong(Current);
    }

    private void PlaySong(SongItem song)
    {
        try
        {
            SongsGrid.SelectedItem = song;
            player.Play(song.Path);
            NowTitle.Text = song.Title;
            NowArtist.Text = song.Artist;
        }
        catch (Exception ex) { MessageBox.Show("No se pudo reproducir el archivo:\n" + ex.Message); }
    }

    private void OnPlaybackStopped()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (songs.Count == 0 || Current is null) return;
            int currentIndex = songs.IndexOf(Current);
            if (currentIndex < 0) return;

            if (PlaybackModeBox.SelectedIndex == 1)
            {
                PlaySong(songs[currentIndex]);
                return;
            }

            int nextIndex;
            if (PlaybackModeBox.SelectedIndex == 2)
            {
                nextIndex = songs.Count == 1 ? currentIndex : Random.Shared.Next(songs.Count - 1);
                if (songs.Count > 1 && nextIndex >= currentIndex) nextIndex++;
            }
            else
            {
                nextIndex = (currentIndex + 1) % songs.Count;
            }
            PlaySong(songs[nextIndex]);
        });
    }

    private void Pause_Click(object sender, RoutedEventArgs e) => player.Pause();
    private void Stop_Click(object sender, RoutedEventArgs e) => player.Stop();

    private void ResetEq_Click(object sender, RoutedEventArgs e)
    {
        foreach (var slider in eqSliders) slider.Value = 0;
    }

    private void EditMetadata_Click(object sender, RoutedEventArgs e)
    {
        MainTabs.SelectedIndex = 2;
        LoadMetadata();
    }
    private void ShowLibrary_Click(object sender, RoutedEventArgs e) => MainTabs.SelectedIndex = 0;
    private void ShowEqualizer_Click(object sender, RoutedEventArgs e) => MainTabs.SelectedIndex = 1;

    private void LoadMetadata()
    {
        if (Current is null) return;
        try
        {
            var f = TagLib.File.Create(Current.Path);
            TitleBox.Text = f.Tag.Title ?? "";
            ArtistBox.Text = string.Join(", ", f.Tag.Performers ?? Array.Empty<string>());
            AlbumBox.Text = f.Tag.Album ?? "";
            GenreBox.Text = string.Join(", ", f.Tag.Genres ?? Array.Empty<string>());
        }
        catch (Exception ex) { MessageBox.Show("No se pudieron leer los metadatos: " + ex.Message); }
    }

    private void SaveMetadata_Click(object sender, RoutedEventArgs e)
    {
        if (Current is null) { MessageBox.Show("Selecciona una canción primero."); return; }
        try
        {
            var f = TagLib.File.Create(Current.Path);
            f.Tag.Title = TitleBox.Text;
            f.Tag.Performers = string.IsNullOrWhiteSpace(ArtistBox.Text) ? Array.Empty<string>() : new[] { ArtistBox.Text };
            f.Tag.Album = AlbumBox.Text;
            f.Tag.Genres = string.IsNullOrWhiteSpace(GenreBox.Text) ? Array.Empty<string>() : new[] { GenreBox.Text };
            f.Save();
            Current.Title = TitleBox.Text;
            Current.Artist = ArtistBox.Text;
            Current.Album = AlbumBox.Text;
            SongsGrid.Items.Refresh();
            NowTitle.Text = Current.Title;
            NowArtist.Text = Current.Artist;
            MessageBox.Show("Metadatos guardados.");
        }
        catch (Exception ex) { MessageBox.Show("No se pudieron guardar los metadatos: " + ex.Message); }
    }

    protected override void OnClosed(EventArgs e)
    {
        player.Dispose();
        base.OnClosed(e);
    }
}
