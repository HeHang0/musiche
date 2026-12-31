using NAudio.Wave;
using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Windows.Media;
using Windows.Storage.Streams;
#if NETFRAMEWORK
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
#endif

namespace Musiche.Audio
{
    public delegate void AudioStatusChangedEventHandler(object sender, string message);

    public sealed class MediaMetaManager : IDisposable
    {
        public Dispatcher Dispatcher { get; } = Dispatcher.CurrentDispatcher;
        public event AudioStatusChangedEventHandler AudioStatusChanged;
        public event Action<TimeSpan> SeekRequested;

        private SystemMediaTransportControls controls;
        private SystemMediaTransportControlsTimelineProperties timeline;
        private bool unavailable;

#if NETFRAMEWORK
        [Guid("ddb0472d-c911-4a1f-86d9-dc3d71a95f5a")]
        [InterfaceType(ComInterfaceType.InterfaceIsIInspectable)]
        interface ISystemMediaTransportControlsInterop
        {
            SystemMediaTransportControls GetForWindow(IntPtr window, in Guid riid);
        }
#endif

        private bool EnsureControls()
        {
            if (unavailable) return false;
            if (controls != null) return true;
            try
            {
                var hwnd = new WindowInteropHelper(Application.Current.MainWindow).Handle;
                if (hwnd == IntPtr.Zero) return false;
#if NETFRAMEWORK
                var factory = (ISystemMediaTransportControlsInterop)WindowsRuntimeMarshal.GetActivationFactory(typeof(SystemMediaTransportControls));
                controls = factory.GetForWindow(hwnd, new Guid("99FA3FF4-1742-42A6-902E-087D41F965EC"));
#else
                controls = SystemMediaTransportControlsInterop.GetForWindow(hwnd);
#endif
                timeline = new SystemMediaTransportControlsTimelineProperties();
                controls.IsNextEnabled = true;
                controls.IsPreviousEnabled = true;
                controls.IsPauseEnabled = true;
                controls.IsPlayEnabled = true;
                controls.ButtonPressed += OnButton;
                controls.PlaybackPositionChangeRequested += OnSeek;
                controls.IsEnabled = true;
                return true;
            }
            catch (Exception ex)
            {
                // Missing media features must not prevent local audio playback.
                unavailable = true;
                Logger.Logger.Error("Initialize system media controls", ex);
                return false;
            }
        }

        private void OnButton(SystemMediaTransportControls sender, SystemMediaTransportControlsButtonPressedEventArgs args)
        {
            string message;
            switch (args.Button)
            {
                case SystemMediaTransportControlsButton.Play: message = "play"; break;
                case SystemMediaTransportControlsButton.Stop:
                case SystemMediaTransportControlsButton.Pause: message = "pause"; break;
                case SystemMediaTransportControlsButton.Previous: message = "last"; break;
                case SystemMediaTransportControlsButton.Next: message = "next"; break;
                default: return;
            }
            Dispatcher.InvokeAsync(() => AudioStatusChanged?.Invoke(this, message));
        }

        private void OnSeek(SystemMediaTransportControls sender, PlaybackPositionChangeRequestedEventArgs args)
        {
            var position = args.RequestedPlaybackPosition;
            Dispatcher.InvokeAsync(() => SeekRequested?.Invoke(position));
        }

        public void SetMediaMeta(MediaMetadata metadata, bool playing)
        {
            if (metadata == null || !EnsureControls()) return;
            try
            {
                var display = controls.DisplayUpdater;
                display.Type = MediaPlaybackType.Music;
                var music = display.MusicProperties;
                music.Title = metadata.Title ?? string.Empty;
                music.AlbumTitle = metadata.Album ?? string.Empty;
                music.Artist = music.AlbumArtist = metadata.Artist ?? string.Empty;
                display.Thumbnail = null;
                if (metadata.Artwork?.Length > 0 &&
                    Uri.TryCreate(metadata.Artwork[0]?.Src, UriKind.Absolute, out var uri) &&
                    (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
                {
                    display.Thumbnail = RandomAccessStreamReference.CreateFromUri(uri);
                }
                display.Update();
                SetMediaControlPlayState(playing ? PlaybackState.Playing : PlaybackState.Paused);
            }
            catch (Exception ex)
            {
                Logger.Logger.Error("Update media metadata", ex);
            }
        }

        public void SetMediaControlPlayState(PlaybackState state)
        {
            if (!EnsureControls()) return;
            try
            {
                controls.PlaybackStatus = state == PlaybackState.Playing ? MediaPlaybackStatus.Playing :
                    state == PlaybackState.Paused ? MediaPlaybackStatus.Paused : MediaPlaybackStatus.Stopped;
            }
            catch (Exception ex)
            {
                Logger.Logger.Error("Update media status", ex);
            }
        }

        public void UpdateMediaControlTimeline(TimeSpan position, TimeSpan endTime)
        {
            if (!EnsureControls()) return;
            timeline.StartTime = timeline.MinSeekTime = TimeSpan.Zero;
            timeline.EndTime = timeline.MaxSeekTime = endTime;
            UpdateMediaControlPosition(position);
        }

        public void UpdateMediaControlPosition(TimeSpan position)
        {
            if (controls == null || unavailable) return;
            try
            {
                timeline.Position = position > timeline.EndTime ? timeline.EndTime : position;
                controls.UpdateTimelineProperties(timeline);
            }
            catch (Exception ex)
            {
                Logger.Logger.Error("Update media timeline", ex);
            }
        }

        public void Dispose()
        {
            unavailable = true;
            if (controls == null) return;
            controls.ButtonPressed -= OnButton;
            controls.PlaybackPositionChangeRequested -= OnSeek;
            controls.IsEnabled = false;
            controls = null;
        }
    }
}
