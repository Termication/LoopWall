using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using LoopWall.App.Models;
using LoopWall.App.Services;

namespace LoopWall.App;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<WallpaperVideo> _videos = [];
    private readonly SettingsService _settingsService = new();
    private readonly VideoLibraryService _libraryService = new();
    private readonly DesktopWallpaperService _wallpaperService = new();
    private readonly WallpaperAutomationService _automationService;
    private readonly StartupService _startupService = new();
    private AppSettings _settings = new();
    private bool _isPlaying;
    private bool _loadingAutomationSettings;

    public MainWindow()
    {
        InitializeComponent();
        VideoList.ItemsSource = _videos;
        _automationService = new WallpaperAutomationService(_wallpaperService);
        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
        _wallpaperService.Error += WallpaperService_Error;
        _automationService.StateChanged += AutomationService_StateChanged;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _settings = await _settingsService.LoadAsync();

        _loadingAutomationSettings = true;
        PauseWhenFullscreenCheckBox.IsChecked = _settings.PauseWhenFullscreen;
        PauseOnBatteryCheckBox.IsChecked = _settings.PauseOnBattery;
        _settings.StartWithWindows = _settings.StartWithWindows || _startupService.IsEnabled;
        StartWithWindowsCheckBox.IsChecked = _settings.StartWithWindows;
        _loadingAutomationSettings = false;
        ConfigureAutomation();
        _automationService.Start();

        foreach (var video in _libraryService.CreateEntries(_settings.VideoPaths))
            _videos.Add(video);

        UpdateLibraryCount();

        var last = _videos.FirstOrDefault(v =>
            string.Equals(v.FullPath, _settings.LastSelectedVideo, StringComparison.OrdinalIgnoreCase));

        if (last is not null)
            VideoList.SelectedItem = last;

        StatusText.Text = "Library loaded";
    }

    private async void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        try
        {
            _settings.VideoPaths = _videos.Select(v => v.FullPath).ToList();
            _settings.LastSelectedVideo = (VideoList.SelectedItem as WallpaperVideo)?.FullPath;
            await _settingsService.SaveAsync(_settings);
        }
        catch
        {
            // Closing should not be blocked by a settings write failure.
        }

        VideoPreview.Stop();
        VideoPreview.Source = null;
        _automationService.StateChanged -= AutomationService_StateChanged;
        _automationService.Dispose();
        _wallpaperService.Error -= WallpaperService_Error;
        _wallpaperService.Dispose();
    }

    private async void ImportVideosButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Import videos into LoopWall",
            Filter = "Video files|*.mp4;*.wmv;*.avi;*.mov;*.mkv;*.webm;*.mpeg;*.mpg|All files|*.*",
            Multiselect = true,
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) != true)
            return;

        var existing = new HashSet<string>(_videos.Select(v => v.FullPath),
            StringComparer.OrdinalIgnoreCase);

        foreach (var video in _libraryService.CreateEntries(dialog.FileNames))
        {
            if (existing.Add(video.FullPath))
                _videos.Add(video);
        }

        UpdateLibraryCount();
        _settings.VideoPaths = _videos.Select(v => v.FullPath).ToList();
        await _settingsService.SaveAsync(_settings);

        StatusText.Text = $"Imported {dialog.FileNames.Length} selected file(s)";
        if (VideoList.SelectedItem is null && _videos.Count > 0)
            VideoList.SelectedIndex = 0;
    }

    private void VideoList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (VideoList.SelectedItem is not WallpaperVideo selected)
            return;

        try
        {
            VideoPreview.Stop();
            VideoPreview.Source = new Uri(selected.FullPath, UriKind.Absolute);
            EmptyPreview.Visibility = Visibility.Collapsed;
            PreviewStateText.Text = "LOADING";
            SelectedVideoName.Text = selected.FileName;
            SelectedVideoDetails.Text = $"{selected.Extension}  •  {selected.FullPath}";
            PlayPauseButton.IsEnabled = false;
            StopButton.IsEnabled = false;
            NativeEngineTestButton.IsEnabled = File.Exists(selected.FullPath);
            ApplyWallpaperButton.IsEnabled = File.Exists(selected.FullPath);
            StopWallpaperButton.IsEnabled = _wallpaperService.IsRunning;
            _isPlaying = false;
            PlayPauseButton.Content = "Play";
            StatusText.Text = "Opening video preview...";
        }
        catch (Exception ex)
        {
            ShowPlaybackError($"Could not open this video: {ex.Message}");
        }
    }

    private void VideoPreview_MediaOpened(object sender, RoutedEventArgs e)
    {
        var duration = VideoPreview.NaturalDuration.HasTimeSpan
            ? VideoPreview.NaturalDuration.TimeSpan.ToString(@"hh\:mm\:ss")
            : "Unknown duration";

        SelectedVideoDetails.Text = $"{duration}  •  Preview ready";
        PreviewStateText.Text = "READY";
        PlayPauseButton.IsEnabled = true;
        StopButton.IsEnabled = true;
        VideoPreview.Volume = _settings.MutePreview ? 0 : Math.Clamp(_settings.PreviewVolume / 100.0, 0, 1);
        VideoPreview.Position = TimeSpan.Zero;
        VideoPreview.Play();
        _isPlaying = true;
        PlayPauseButton.Content = "Pause";
        PreviewStateText.Text = "PLAYING";
        StatusText.Text = "Preview playing";
    }

    private void VideoPreview_MediaEnded(object sender, RoutedEventArgs e)
    {
        // Loop the preview. The final wallpaper engine will use a more controlled
        // frame pipeline to improve loop transitions and resource usage.
        VideoPreview.Position = TimeSpan.Zero;
        VideoPreview.Play();
        _isPlaying = true;
        PlayPauseButton.Content = "Pause";
    }

    private void VideoPreview_MediaFailed(object sender, ExceptionRoutedEventArgs e)
    {
        ShowPlaybackError(e.ErrorException?.Message ?? "The Windows media player could not decode this file.");
    }

    private void PlayPauseButton_Click(object sender, RoutedEventArgs e)
    {
        if (VideoPreview.Source is null)
            return;

        if (_isPlaying)
        {
            VideoPreview.Pause();
            _isPlaying = false;
            PlayPauseButton.Content = "Play";
            PreviewStateText.Text = "PAUSED";
            StatusText.Text = "Preview paused";
        }
        else
        {
            VideoPreview.Play();
            _isPlaying = true;
            PlayPauseButton.Content = "Pause";
            PreviewStateText.Text = "PLAYING";
            StatusText.Text = "Preview playing";
        }
    }

    private void StopButton_Click(object sender, RoutedEventArgs e)
    {
        if (VideoPreview.Source is null)
            return;

        VideoPreview.Stop();
        _isPlaying = false;
        PlayPauseButton.Content = "Play";
        PreviewStateText.Text = "STOPPED";
        StatusText.Text = "Preview stopped";
    }

    private void NativeEngineTestButton_Click(object sender, RoutedEventArgs e)
    {
        if (VideoList.SelectedItem is not WallpaperVideo selected)
            return;

        try
        {
            var testWindow = new Views.NativeEngineTestWindow(selected)
            {
                Owner = this
            };
            testWindow.Show();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this,
                $"Could not open the native engine test window: {ex.Message}",
                "LoopWall native engine", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
        }
    }

    private void ApplyWallpaperButton_Click(object sender, RoutedEventArgs e)
    {
        if (VideoList.SelectedItem is not WallpaperVideo selected)
            return;

        try
        {
            // The wallpaper engine becomes the only active playback path.
            // Leaving the WPF preview running would keep a second media graph
            // alive and can make the machine do unnecessary work before sleep.
            VideoPreview.Stop();
            _isPlaying = false;
            PreviewStateText.Text = "STOPPED";
            PlayPauseButton.Content = "Play";

            _wallpaperService.Apply(selected.FullPath);
            SetWallpaperMode($"Wallpaper active ({_wallpaperService.MonitorCount} monitor{(_wallpaperService.MonitorCount == 1 ? "" : "s")})", active: true);
            StopWallpaperButton.IsEnabled = true;
            ApplyWallpaperButton.IsEnabled = true;
            StatusText.Text = _wallpaperService.RendererWarning
                ?? $"Wallpaper attached behind desktop icons using {_wallpaperService.RenderingMode}";
            _automationService.Refresh();
        }
        catch (Exception ex)
        {
            SetWallpaperMode("Wallpaper unavailable", active: false, error: true);
            StopWallpaperButton.IsEnabled = false;
            StatusText.Text = "Wallpaper could not be applied";
            System.Windows.MessageBox.Show(this,
                $"Could not apply the wallpaper: {ex.Message}",
                "LoopWall desktop wallpaper", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
        }
    }

    private void StopWallpaperButton_Click(object sender, RoutedEventArgs e)
    {
        _wallpaperService.Stop();
        _automationService.Refresh();
        SetWallpaperMode("Preview mode", active: false);
        StopWallpaperButton.IsEnabled = false;
        StatusText.Text = "Desktop wallpaper stopped";
    }

    private void WallpaperService_Error(object? sender, DesktopWallpaperErrorEventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => WallpaperService_Error(sender, e));
            return;
        }

        SetWallpaperMode("Wallpaper engine error", active: false, error: true);
        StopWallpaperButton.IsEnabled = _wallpaperService.IsRunning;
        StatusText.Text = e.Message;
    }

    private void AutomationService_StateChanged(object? sender, WallpaperAutomationStateChangedEventArgs e)
    {
        if (!_wallpaperService.IsRunning)
            return;

        if (e.IsPaused)
        {
            StatusText.Text = e.Reason ?? "Wallpaper paused by automation";
            return;
        }

        StatusText.Text = _wallpaperService.RendererWarning
            ?? $"Wallpaper attached behind desktop icons using {_wallpaperService.RenderingMode}";
    }

    private async void AutomationSettingChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingAutomationSettings)
            return;

        _settings.PauseWhenFullscreen = PauseWhenFullscreenCheckBox.IsChecked == true;
        _settings.PauseOnBattery = PauseOnBatteryCheckBox.IsChecked == true;
        ConfigureAutomation();
        _automationService.Refresh();
        await SaveSettingsQuietlyAsync();
    }

    private async void StartupSettingChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingAutomationSettings)
            return;

        var enabled = StartWithWindowsCheckBox.IsChecked == true;
        try
        {
            _startupService.SetEnabled(enabled);
            _settings.StartWithWindows = enabled;
            StatusText.Text = enabled ? "LoopWall will start with Windows" : "LoopWall startup disabled";
            await SaveSettingsQuietlyAsync();
        }
        catch (Exception ex)
        {
            _loadingAutomationSettings = true;
            StartWithWindowsCheckBox.IsChecked = _startupService.IsEnabled;
            _loadingAutomationSettings = false;
            StatusText.Text = $"Could not update startup: {ex.Message}";
        }
    }

    private void ConfigureAutomation()
    {
        _automationService.PauseWhenFullscreen = _settings.PauseWhenFullscreen;
        _automationService.PauseOnBattery = _settings.PauseOnBattery;
    }

    private async Task SaveSettingsQuietlyAsync()
    {
        try
        {
            _settings.VideoPaths = _videos.Select(v => v.FullPath).ToList();
            _settings.LastSelectedVideo = (VideoList.SelectedItem as WallpaperVideo)?.FullPath;
            await _settingsService.SaveAsync(_settings);
        }
        catch
        {
            // Automation settings should not interrupt wallpaper playback.
        }
    }

    private void UpdateLibraryCount()
    {
        LibraryCountText.Text = $"{_videos.Count} video{(_videos.Count == 1 ? "" : "s")}";
    }

    private void SetWallpaperMode(string text, bool active, bool error = false)
    {
        EngineModeText.Text = text;
        var badgeKey = error ? "ErrorBadgeBrush" : active ? "SuccessBadgeBrush" : "NeutralBadgeBrush";
        var dotKey = error ? "ErrorDotBrush" : active ? "SuccessDotBrush" : "NeutralDotBrush";
        EngineModeBadge.Background = (System.Windows.Media.Brush)FindResource(badgeKey);
        EngineModeDot.Fill = (System.Windows.Media.Brush)FindResource(dotKey);
        EngineModeText.Foreground = (System.Windows.Media.Brush)FindResource(error ? "ErrorTextBrush" : "MutedBrush");
    }

    private void ShowPlaybackError(string message)
    {
        _isPlaying = false;
        PlayPauseButton.IsEnabled = false;
        StopButton.IsEnabled = false;
        PreviewStateText.Text = "UNAVAILABLE";
        EmptyPreview.Visibility = Visibility.Visible;
        StatusText.Text = "Video preview failed";
        System.Windows.MessageBox.Show(this,
            $"{message}\n\nSome formats or codecs may not be supported by the Windows preview player. We will improve format support in the native playback engine.",
            "LoopWall video preview", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
    }
}
