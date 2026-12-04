using Microsoft.Win32;
using RhythmDesktop.Models;
using RhythmDesktop.Services;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace RhythmDesktop;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<SongItem> songs = new();
    private readonly AudioPlayer player = new();
    private readonly List<Slider> eqSliders = new();
    private readonly ICollectionView songsView;

    private SongItem? playingSong;
    private string? lastImportDirectory;
    private bool isPaused;
    private bool isImporting;
    private bool sessionLoaded;

    private static readonly string[] AudioExtensions =
    {
        ".mp3", ".wav", ".aiff", ".aif", ".wma", ".flac", ".opus",
        ".ogg", ".oga", ".m4a", ".aac", ".mp4", ".ape", ".alac",
        ".wv", ".ac3", ".dts", ".amr", ".aifc"
    };

    private static readonly string SessionDirectory =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                     "RhythmDesktop");

    private static readonly string SessionFile =
        Path.Combine(SessionDirectory, "library.json");

    private SongItem? Current => SongsGrid.SelectedItem as SongItem;

    private sealed class SessionData
    {
        public List<string> SongPaths { get; set; } = new();
        public string? LastSongPath { get; set; }
    }

    public MainWindow()
    {
        InitializeComponent();

        songsView = CollectionViewSource.GetDefaultView(songs);
        songsView.Filter = FilterSong;
        SongsGrid.ItemsSource = songsView;

        player.PlaybackStopped += OnPlaybackStopped;
        BuildEqualizer();

        Loaded += MainWindow_Loaded;
        UpdateLibraryStatus();
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        if (sessionLoaded)
            return;

        sessionLoaded = true;
        await RestoreSessionAsync();
    }

    private async Task RestoreSessionAsync()
    {
        if (!File.Exists(SessionFile))
            return;

        try
        {
            string json = await File.ReadAllTextAsync(SessionFile);
            var session = JsonSerializer.Deserialize<SessionData>(json);
            if (session is null)
                return;

            LibraryStatus.Text = "Restaurando biblioteca…";
            var restored = new List<SongItem>();

            foreach (string path in session.SongPaths.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!File.Exists(path))
                    continue;

                try
                {
                    restored.Add(await Task.Run(() => ReadSong(path)));
                }
                catch
                {
                    // Skip inaccessible or invalid files but keep restoring the rest.
                }
            }

            foreach (SongItem song in restored)
                songs.Add(song);

            if (!string.IsNullOrWhiteSpace(session.LastSongPath))
            {
                playingSong = songs.FirstOrDefault(song =>
                    string.Equals(song.Path, session.LastSongPath, StringComparison.OrdinalIgnoreCase));

                if (playingSong is not null)
                {
                    SongsGrid.SelectedItem = playingSong;
                    NowTitle.Text = playingSong.Title;
                    NowArtist.Text = string.IsNullOrWhiteSpace(playingSong.Artist)
                        ? "Artista desconocido"
                        : playingSong.Artist;
                    // The last track is restored, but playback does not start unexpectedly.
                    PauseButton.Content = "Ⅱ  Pausar";
                }
            }

            UpdateLibraryStatus();
            if (playingSong is not null)
                LibraryStatus.Text += " · última sesión restaurada";
        }
        catch (Exception ex)
        {
            LibraryStatus.Text = "No se pudo restaurar la sesión";
            MessageBox.Show("No se pudo recuperar la biblioteca guardada:\n" + ex.Message,
                "Rhythm Desktop", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void SaveSession()
    {
        try
        {
            Directory.CreateDirectory(SessionDirectory);

            var session = new SessionData
            {
                SongPaths = songs.Select(song => song.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                LastSongPath = playingSong?.Path
            };

            string json = JsonSerializer.Serialize(session, new JsonSerializerOptions
            {
                WriteIndented = true
            });

            File.WriteAllText(SessionFile, json);
        }
        catch
        {
            // Session persistence is best-effort and must never interrupt playback.
        }
    }

    private void BuildEqualizer()
    {
        string[] labels = { "31", "62", "125", "250", "500", "1k", "2k", "4k", "8k", "16k" };

        for (int i = 0; i < labels.Length; i++)
        {
            var panel = new StackPanel
            {
                Margin = new Thickness(4),
                VerticalAlignment = VerticalAlignment.Center
            };

            var valueLabel = new TextBlock
            {
                Text = "0.0 dB",
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 8),
                Foreground = System.Windows.Media.Brushes.White
            };

            var slider = new Slider
            {
                Minimum = -12,
                Maximum = 12,
                Value = 0,
                Height = 190,
                Orientation = Orientation.Vertical,
                TickFrequency = 1,
                IsSnapToTickEnabled = false,
                ToolTip = $"{labels[i]} Hz"
            };

            int band = i;
            slider.ValueChanged += (_, args) =>
            {
                player.SetEqualizerGain(band, (float)args.NewValue);
                valueLabel.Text = $"{args.NewValue:0.0} dB";
            };

            panel.Children.Add(valueLabel);
            panel.Children.Add(slider);
            panel.Children.Add(new TextBlock
            {
                Text = labels[i],
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 8, 0, 0),
                Foreground = System.Windows.Media.Brushes.Gainsboro
            });

            EqPanel.Children.Add(panel);
            eqSliders.Add(slider);
        }
    }

    private async void AddMusic_Click(object sender, RoutedEventArgs e)
    {
        if (isImporting)
            return;

        string musicFolder = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
        string initialFolder = !string.IsNullOrWhiteSpace(lastImportDirectory) &&
                               Directory.Exists(lastImportDirectory)
            ? lastImportDirectory
            : Directory.Exists(musicFolder) ? musicFolder : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var dialog = new OpenFileDialog
        {
            Title = "Añadir archivos de música",
            InitialDirectory = initialFolder,
            Multiselect = true,
            CheckFileExists = true,
            RestoreDirectory = true,
            Filter = "Archivos de audio|" + string.Join(";", AudioExtensions.Select(ext => "*" + ext)) +
                     "|Todos los archivos|*.*"
        };

        if (dialog.ShowDialog() != true)
            return;

        lastImportDirectory = Path.GetDirectoryName(dialog.FileNames[0]);
        await ImportFilesAsync(dialog.FileNames);
    }

    private async void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        if (isImporting)
            return;

        var dialog = new OpenFolderDialog
        {
            Title = "Selecciona una carpeta que contenga música",
            Multiselect = false
        };

        if (Directory.Exists(lastImportDirectory))
            dialog.InitialDirectory = lastImportDirectory;
        else
        {
            string musicFolder = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
            if (Directory.Exists(musicFolder))
                dialog.InitialDirectory = musicFolder;
        }

        if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(dialog.FolderName))
            return;

        lastImportDirectory = dialog.FolderName;

        try
        {
            isImporting = true;
            LibraryStatus.Text = "Buscando música en la carpeta y sus subcarpetas…";

            string[] files = await Task.Run(() => FindAudioFiles(dialog.FolderName));
            await ImportFilesAsync(files, alreadyMarkedImporting: true);

            if (files.Length == 0)
                LibraryStatus.Text = "No se encontraron archivos de audio compatibles.";
        }
        catch (Exception ex)
        {
            MessageBox.Show("No se pudo leer la carpeta:\n" + ex.Message,
                "Importación", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            isImporting = false;
        }
    }

    private static string[] FindAudioFiles(string rootFolder)
    {
        var allowed = new HashSet<string>(AudioExtensions, StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            ReturnSpecialDirectories = false,
            AttributesToSkip = FileAttributes.ReparsePoint
        };

        return Directory.EnumerateFiles(rootFolder, "*", options)
            .Where(path => allowed.Contains(Path.GetExtension(path)))
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private async Task ImportFilesAsync(IEnumerable<string> filePaths, bool alreadyMarkedImporting = false)
    {
        if (!alreadyMarkedImporting)
            isImporting = true;

        int added = 0;
        int skipped = 0;

        try
        {
            var knownPaths = new HashSet<string>(
                songs.Select(song => song.Path),
                StringComparer.OrdinalIgnoreCase);

            foreach (string path in filePaths)
            {
                if (!knownPaths.Add(path))
                {
                    skipped++;
                    continue;
                }

                try
                {
                    SongItem song = await Task.Run(() => ReadSong(path));
                    songs.Add(song);
                    added++;
                }
                catch
                {
                    skipped++;
                }
            }

            UpdateLibraryStatus();
            LibraryStatus.Text = $"{added} añadida(s) · {skipped} duplicada(s) u omitida(s)";
            SaveSession();
        }
        finally
        {
            if (!alreadyMarkedImporting)
                isImporting = false;
        }
    }

    private static SongItem ReadSong(string path)
    {
        string fallbackTitle = Path.GetFileNameWithoutExtension(path);

        try
        {
            var tagFile = TagLib.File.Create(path);
            return new SongItem
            {
                Path = path,
                Title = string.IsNullOrWhiteSpace(tagFile.Tag.Title) ? fallbackTitle : tagFile.Tag.Title,
                Artist = string.Join(", ", tagFile.Tag.Performers ?? Array.Empty<string>()),
                Album = tagFile.Tag.Album ?? "",
                Duration = tagFile.Properties.Duration.ToString(@"m\:ss")
            };
        }
        catch
        {
            return new SongItem
            {
                Path = path,
                Title = fallbackTitle,
                Artist = "",
                Album = "",
                Duration = ""
            };
        }
    }

    private bool FilterSong(object item)
    {
        if (item is not SongItem song)
            return false;

        string query = SearchBox?.Text?.Trim() ?? "";
        return query.Length == 0 ||
               song.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               song.Artist.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               song.Album.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        songsView.Refresh();
        UpdateLibraryStatus();
    }

    private void SongsGrid_DoubleClick(object sender, MouseButtonEventArgs e) => PlaySelected();

    private void SongsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Current is not null)
            LoadMetadata();
    }

    private void Play_Click(object sender, RoutedEventArgs e) => PlaySelected();

    private void PlaySelected()
    {
        SongItem? selected = Current ?? playingSong;
        if (selected is null)
        {
            MessageBox.Show("Selecciona una canción primero.", "Rhythm Desktop",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        PlaySong(selected);
    }

    private void PlaySong(SongItem song)
    {
        try
        {
            player.Play(song.Path);

            playingSong = song;
            isPaused = false;
            SongsGrid.SelectedItem = song;
            SongsGrid.ScrollIntoView(song);

            NowTitle.Text = song.Title;
            NowArtist.Text = string.IsNullOrWhiteSpace(song.Artist) ? "Artista desconocido" : song.Artist;
            PauseButton.Content = "Ⅱ  Pausar";

            SaveSession();
        }
        catch (Exception ex)
        {
            playingSong = null;
            SaveSession();
            MessageBox.Show("No se pudo reproducir el archivo:\n" + ex.Message,
                "Error de reproducción", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Previous_Click(object sender, RoutedEventArgs e)
    {
        if (songs.Count == 0)
            return;

        SongItem? reference = playingSong ?? Current;
        int index = reference is null ? 0 : songs.IndexOf(reference);
        if (index < 0)
            index = 0;

        int previousIndex = (index - 1 + songs.Count) % songs.Count;
        PlaySong(songs[previousIndex]);
    }

    private void Next_Click(object sender, RoutedEventArgs e) => PlayNext();

    private void PlayNext()
    {
        if (songs.Count == 0)
            return;

        SongItem? reference = playingSong ?? Current;
        int currentIndex = reference is null ? -1 : songs.IndexOf(reference);

        int nextIndex;
        if (PlaybackModeBox.SelectedIndex == 1 && currentIndex >= 0)
        {
            nextIndex = currentIndex;
        }
        else if (PlaybackModeBox.SelectedIndex == 2)
        {
            nextIndex = songs.Count == 1
                ? 0
                : Random.Shared.Next(songs.Count - 1);

            if (songs.Count > 1 && currentIndex >= 0 && nextIndex >= currentIndex)
                nextIndex++;
        }
        else
        {
            nextIndex = (currentIndex + 1) % songs.Count;
        }

        PlaySong(songs[nextIndex]);
    }

    private void OnPlaybackStopped()
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (playingSong is null || songs.Count == 0)
                return;

            if (PlaybackModeBox.SelectedIndex == 1)
            {
                PlaySong(playingSong);
                return;
            }

            PlayNext();
        });
    }

    private void Pause_Click(object sender, RoutedEventArgs e)
    {
        if (playingSong is null)
            return;

        if (isPaused)
        {
            player.Resume();
            isPaused = false;
            PauseButton.Content = "Ⅱ  Pausar";
        }
        else
        {
            player.Pause();
            isPaused = true;
            PauseButton.Content = "▶  Reanudar";
        }
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        player.Stop();
        isPaused = false;

        // Keep the last track recorded so it can be restored on next launch.
        NowTitle.Text = playingSong?.Title ?? "Nada se está reproduciendo";
        NowArtist.Text = playingSong is null ? "Añade canciones para comenzar" : "Detenido";
        PauseButton.Content = "Ⅱ  Pausar";
        SaveSession();
    }

    private void RemoveSong_Click(object sender, RoutedEventArgs e)
    {
        if (Current is null)
            return;

        SongItem selected = Current;
        if (ReferenceEquals(playingSong, selected))
        {
            player.Stop();
            playingSong = null;
            isPaused = false;
            NowTitle.Text = "Nada se está reproduciendo";
            NowArtist.Text = "Añade canciones para comenzar";
        }

        songs.Remove(selected);
        SongsGrid.SelectedItem = null;
        UpdateLibraryStatus();
        SaveSession();
    }

    private void ResetEq_Click(object sender, RoutedEventArgs e)
    {
        foreach (Slider slider in eqSliders)
            slider.Value = 0;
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
        if (Current is null)
        {
            TitleBox.Text = "";
            ArtistBox.Text = "";
            AlbumBox.Text = "";
            GenreBox.Text = "";
            return;
        }

        try
        {
            var file = TagLib.File.Create(Current.Path);
            TitleBox.Text = file.Tag.Title ?? "";
            ArtistBox.Text = string.Join(", ", file.Tag.Performers ?? Array.Empty<string>());
            AlbumBox.Text = file.Tag.Album ?? "";
            GenreBox.Text = string.Join(", ", file.Tag.Genres ?? Array.Empty<string>());
        }
        catch (Exception ex)
        {
            MessageBox.Show("No se pudieron leer los metadatos:\n" + ex.Message,
                "Metadatos", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void SaveMetadata_Click(object sender, RoutedEventArgs e)
    {
        if (Current is null)
        {
            MessageBox.Show("Selecciona una canción primero.", "Rhythm Desktop",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            var file = TagLib.File.Create(Current.Path);
            file.Tag.Title = TitleBox.Text.Trim();
            file.Tag.Performers = string.IsNullOrWhiteSpace(ArtistBox.Text)
                ? Array.Empty<string>()
                : new[] { ArtistBox.Text.Trim() };
            file.Tag.Album = AlbumBox.Text.Trim();
            file.Tag.Genres = string.IsNullOrWhiteSpace(GenreBox.Text)
                ? Array.Empty<string>()
                : new[] { GenreBox.Text.Trim() };
            file.Save();

            Current.Title = string.IsNullOrWhiteSpace(file.Tag.Title)
                ? Path.GetFileNameWithoutExtension(Current.Path)
                : file.Tag.Title;
            Current.Artist = string.Join(", ", file.Tag.Performers ?? Array.Empty<string>());
            Current.Album = file.Tag.Album ?? "";

            SongsGrid.Items.Refresh();
            songsView.Refresh();
            NowTitle.Text = Current.Title;
            NowArtist.Text = string.IsNullOrWhiteSpace(Current.Artist)
                ? "Artista desconocido"
                : Current.Artist;

            SaveSession();

            MessageBox.Show("Metadatos guardados correctamente.", "Rhythm Desktop",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show("No se pudieron guardar los metadatos:\n" + ex.Message,
                "Error de metadatos", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void UpdateLibraryStatus()
    {
        int visible = songsView?.Cast<object>().Count() ?? songs.Count;
        LibraryStatus.Text = $"{visible} de {songs.Count} canciones";
    }

    protected override void OnClosed(EventArgs e)
    {
        SaveSession();
        player.PlaybackStopped -= OnPlaybackStopped;
        player.Dispose();
        base.OnClosed(e);
    }
}
