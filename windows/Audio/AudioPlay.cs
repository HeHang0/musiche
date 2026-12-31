using NAudio.Wave;
using System;
using System.Windows.Threading;

namespace Musiche.Audio
{
    public delegate void PlatStateChangedEventHandler(object sender, PlaybackState state);
    public delegate void AudioInitializedEventHandler(object sender, TimeSpan totalTime);
    public class AudioPlay : IDisposable
    {
        AudioFileReader mediaFoundationReader = null;
        WaveOut wasapiOut = null;
        public event PlatStateChangedEventHandler PlatStateChanged;
        public event AudioInitializedEventHandler AudioInitialized;
        private readonly Dispatcher _dispatcher;
        public Dispatcher Dispatcher => _dispatcher;
        readonly DispatcherTimer fadeInTimer;
        float fadeInVolume = 0;
        bool fadeIn = false;
        public AudioPlay()
        {
            _dispatcher = Dispatcher.CurrentDispatcher;
            fadeInTimer = new DispatcherTimer();
            fadeInTimer.Interval = TimeSpan.FromMilliseconds(100);
            fadeInTimer.Tick += OnFadeInTimerTick;
        }

        private void OnFadeInTimerTick(object sender, EventArgs e)
        {
            double wasapiOutVolume = Math.Round(wasapiOut.Volume, 2);
            if (fadeInVolume > 0 && fadeInVolume > wasapiOutVolume && fadeInVolume <= 1)
            {
                wasapiOut.Volume = (float)Math.Min(fadeInVolume, wasapiOutVolume + 0.1);
            }
            else
            {
                fadeInVolume = 0;
                (sender as DispatcherTimer).Stop();
            }
        }

        public bool PlaybackFailed { get; private set; }

        public void Dispose()
        {
            fadeInTimer.Stop();
            fadeInVolume = 0;
            if (wasapiOut != null)
            {
                wasapiOut.PlaybackStopped -= WasapiOut_PlaybackStopped;
                wasapiOut.Dispose();
                wasapiOut = null;
            }
            mediaFoundationReader?.Dispose();
            mediaFoundationReader = null;
        }

        private void WasapiOut_PlaybackStopped(object sender, StoppedEventArgs e)
        {
            // WaveOut posts this event asynchronously, sometimes after a track switch.
            if (!ReferenceEquals(sender, wasapiOut)) return;
            FinishPlayback(e.Exception);
        }

        private void FinishPlayback(Exception error)
        {
            Dispose();
            _progress = 0;
            PlaybackFailed = error != null;
            if (PlaybackFailed) Logger.Logger.Error("Audio playback failed", error.GetType().Name, error.HResult);
            PlatStateChanged?.Invoke(this, PlaybackState.Stopped);
        }

        public void Play(string url)
        {
            if (string.IsNullOrEmpty(url))
            {
                Play();
                return;
            }
            Dispose();
            PlaybackFailed = false;
            try
            {
                mediaFoundationReader = new AudioFileReader(url);
                wasapiOut = new WaveOut();
                wasapiOut.PlaybackStopped += WasapiOut_PlaybackStopped;
                wasapiOut.Init(mediaFoundationReader);
                if (_progress > 0) Progress = _progress;
                RunFadeIn();
                wasapiOut.Play();
            }
            catch (Exception ex)
            {
                FinishPlayback(ex);
                return;
            }
            AudioInitialized?.Invoke(this, mediaFoundationReader.TotalTime);
            PlatStateChanged?.Invoke(this, wasapiOut.PlaybackState);
        }

        public void Seek(TimeSpan position)
        {
            if (mediaFoundationReader == null) return;
            var end = mediaFoundationReader.TotalTime;
            mediaFoundationReader.CurrentTime = position < TimeSpan.Zero ? TimeSpan.Zero :
                position > end ? end : position;
        }

        private void RunFadeIn()
        {
            if (fadeIn && _volume > 0)
            {
                fadeInVolume = (float)Math.Round(_volume * 1.0f / 100, 2);
                wasapiOut.Volume = 0;
                fadeInTimer.Start();
            }
            else
            {
                Volume = _volume;
            }
        }

        public void Play()
        {
            if (mediaFoundationReader != null)
            {
                RunFadeIn();
                wasapiOut?.Play();
                PlatStateChanged?.Invoke(this, wasapiOut?.PlaybackState ?? PlaybackState.Stopped);
            }
        }

        public void SetFadeIn(bool fadeIn)
        {
            this.fadeIn = fadeIn;
        }

        public void Pause()
        {
            if (mediaFoundationReader == null) return;
            wasapiOut?.Pause();
            PlatStateChanged?.Invoke(this, wasapiOut?.PlaybackState ?? PlaybackState.Stopped);
        }

        public TimeSpan CurrentTimeSpan
        {
            get
            {
                return mediaFoundationReader?.CurrentTime ?? TimeSpan.Zero;
            }
        }

        public string CurrentTime
        {
            get
            {
                return mediaFoundationReader?.CurrentTime.ToString("mm\\:ss") ?? "";
            }
        }

        public string TotalTime
        {
            get
            {
                return mediaFoundationReader?.TotalTime.ToString("mm\\:ss") ?? "";
            }
        }

        public bool Playing
        {
            get
            {
                return wasapiOut?.PlaybackState == PlaybackState.Playing;
            }
        }

        public bool Stopped
        {
            get
            {
                return (wasapiOut?.PlaybackState ?? PlaybackState.Stopped) == PlaybackState.Stopped;
            }
        }

        public int _volume = 100;
        public int Volume
        {
            get
            {
                if (fadeInVolume > 0) return (int)(fadeInVolume * 100);
                return _volume;
            }
            set
            {
                _volume = Math.Min(100, Math.Max(0, value));
                if (wasapiOut != null) wasapiOut.Volume = _volume / 100f;
            }
        }

        private int _progress = 0;
        public int Progress
        {
            get
            {
                if (mediaFoundationReader == null) return _progress;
                return (int)Math.Round((double)mediaFoundationReader.Position * 1000 / mediaFoundationReader.Length);
            }
            set
            {
                if (value < 0 || value > 1000) value = 0;
                if (mediaFoundationReader == null)
                {
                    _progress = value;
                }
                else
                {
                    _progress = 0;
                    mediaFoundationReader.Position = (long)(mediaFoundationReader.Length * (value * 1.0 / 1000));
                }
            }
        }
    }
}
