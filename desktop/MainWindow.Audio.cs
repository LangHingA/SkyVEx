using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Threading;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace SkyVEx.Desktop;

public partial class MainWindow
{
    private readonly DispatcherTimer _audioClock = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly DispatcherTimer _seekDelay = new() { Interval = TimeSpan.FromMilliseconds(140) };
    private ResourceAsset? _audioAsset;
    private string? _audioWork;
    private WaveFileReader? _audioReader;
    private WaveOutEvent? _audioPlayer;
    private VolumeSampleProvider? _audioGain;
    private double _audioSeconds, _audioStartSeconds;
    private int _audioBytesPerSecond;
    private bool _settingAudioPosition;

    private void InitializeAudio()
    {
        _audioClock.Tick += (_, _) => UpdateAudioControls();
        _seekDelay.Tick += (_, _) =>
        {
            _seekDelay.Stop();
            SeekAudio();
        };
    }

    private void ToggleAudio(object? sender, RoutedEventArgs e)
    {
        if (_busy || Assets.SelectedItem is not ResourceAsset { Category: 3 } asset) return;
        if (_audioReader != null && _audioAsset == asset)
        {
            try
            {
                if (_audioPlayer?.PlaybackState == PlaybackState.Playing)
                    _audioPlayer.Pause();
                else
                    StartAudio();
                UpdateAudioControls();
            }
            catch (Exception error) { ReportAudioError(error); }
            return;
        }

        _job = RunJobAsync(async cancellation =>
        {
            ClearAudio();
            PreviewLabel.Text = UiLanguage.Pick("正在解码音频…", "Decoding audio…");
            string work = Path.Combine(_tempRoot, "audio-" + Guid.NewGuid().ToString("N"));
            try
            {
                string path = UsePython
                    ? (await CallAsync<PreviewResult>(Request("preview", asset, work), cancellation)).Path
                    : await AudioDecoder.DecodeAsync(asset, work, "preview.wav", cancellation);
                cancellation.ThrowIfCancellationRequested();
                if (Assets.SelectedItem as ResourceAsset != asset) return;
                _audioReader = new WaveFileReader(path);
                _audioWork = work;
                _audioAsset = asset;
                StartAudio();
                UpdateAudioControls();
            }
            catch
            {
                ClearAudio();
                throw;
            }
            finally
            {
                if (_audioWork != work) DeleteWork(work);
            }
        });
    }

    private void StartAudio()
    {
        if (_audioReader == null) return;
        if (_seekDelay.IsEnabled)
        {
            _seekDelay.Stop();
            ReleasePlayer();
            _audioSeconds = AudioSeek.Value;
        }
        if (_audioPlayer == null)
        {
            if (_audioSeconds >= _audioReader.TotalTime.TotalSeconds) _audioSeconds = 0;
            _audioReader.CurrentTime = TimeSpan.FromSeconds(_audioSeconds);
            _audioStartSeconds = _audioReader.CurrentTime.TotalSeconds;
            // Normalize bank streams with low or unusual sample rates for Windows output.
            var resampled = new WdlResamplingSampleProvider(_audioReader.ToSampleProvider(), 48000);
            _audioGain = new VolumeSampleProvider(resampled) { Volume = (float)(AudioVolume.Value / 100) };
            var output = _audioGain.ToWaveProvider16();
            _audioBytesPerSecond = output.WaveFormat.AverageBytesPerSecond;
            var player = new WaveOutEvent { DesiredLatency = 100 };
            _audioPlayer = player;
            player.PlaybackStopped += (_, args) => Dispatcher.UIThread.Post(() =>
            {
                if (!ReferenceEquals(_audioPlayer, player)) return;
                if (args.Exception != null)
                {
                    ReportAudioError(args.Exception);
                    return;
                }
                ReleasePlayer();
                _audioSeconds = _audioReader?.TotalTime.TotalSeconds ?? 0;
                UpdateAudioControls();
            });
            player.Init(output);
        }
        _audioPlayer.Play();
        _audioClock.Start();
    }

    private void StopAudioPlayback(object? sender, RoutedEventArgs e)
    {
        _seekDelay.Stop();
        ReleasePlayer();
        _audioSeconds = 0;
        UpdateAudioControls();
    }

    private void AudioSeekChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_settingAudioPosition || _audioReader == null) return;
        _seekDelay.Stop();
        _seekDelay.Start();
        SetAudioTime(e.NewValue, _audioReader.TotalTime.TotalSeconds);
    }

    private void SeekAudio()
    {
        bool playing = _audioPlayer?.PlaybackState == PlaybackState.Playing;
        ReleasePlayer();
        _audioSeconds = AudioSeek.Value;
        try
        {
            if (playing && _audioReader != null && _audioSeconds < _audioReader.TotalTime.TotalSeconds)
                StartAudio();
            UpdateAudioControls();
        }
        catch (Exception error) { ReportAudioError(error); }
    }

    private void AudioVolumeChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_audioGain != null) _audioGain.Volume = (float)(e.NewValue / 100);
    }

    private void UpdateAudioControls()
    {
        if (_seekDelay.IsEnabled) return;
        double duration = _audioReader?.TotalTime.TotalSeconds ?? 0;
        if (_audioPlayer != null)
            _audioSeconds = Math.Clamp(_audioStartSeconds + _audioPlayer.GetPosition() / (double)_audioBytesPerSecond, 0, duration);
        _settingAudioPosition = true;
        AudioSeek.Maximum = Math.Max(.001, duration);
        AudioSeek.Value = _audioSeconds;
        _settingAudioPosition = false;
        AudioSeek.IsEnabled = duration > 0;
        StopAudio.IsEnabled = _audioReader != null;
        bool playing = _audioPlayer?.PlaybackState == PlaybackState.Playing;
        PlayAudio.Content = playing ? UiLanguage.Pick("暂停", "Pause") : UiLanguage.Pick("播放", "Play");
        if (!playing) _audioClock.Stop();
        SetAudioTime(_audioSeconds, duration);
    }

    private void SetAudioTime(double current, double duration) =>
        AudioTime.Text = $"{FormatAudioTime(current)} / {FormatAudioTime(duration)}";

    private static string FormatAudioTime(double seconds) =>
        $"{(int)seconds / 60}:{(int)seconds % 60:00}";

    private void ReleasePlayer()
    {
        _audioClock.Stop();
        var player = _audioPlayer;
        _audioPlayer = null;
        _audioGain = null;
        player?.Dispose();
    }

    private void ClearAudio()
    {
        if (_audioReader == null && _audioWork == null) return;
        _seekDelay.Stop();
        ReleasePlayer();
        _audioReader?.Dispose();
        _audioReader = null;
        _audioAsset = null;
        _audioSeconds = 0;
        if (_audioWork is { } work) DeleteWork(work);
        _audioWork = null;
        UpdateAudioControls();
    }

    private void ReportAudioError(Exception error)
    {
        ClearAudio();
        Status.Text = UiLanguage.Pick("试听失败 · ", "Playback failed · ") + error.Message;
        Report(Status.Text);
    }
}
