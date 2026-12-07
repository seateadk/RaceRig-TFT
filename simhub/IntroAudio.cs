using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Threading;

namespace RaceRig.SimHub
{
    internal sealed class IntroAudio : IDisposable
    {
        private readonly Dispatcher dispatcher;
        private readonly Action<string> report;
        private MediaPlayer player;
        private string currentPath;
        private bool loaded;
        private bool playPending;
        private bool playing;

        internal IntroAudio(Dispatcher dispatcher, Action<string> report)
        {
            this.dispatcher = dispatcher;
            this.report = report;
        }

        internal void Prime(string path) { Dispatch(() => Load(path, false)); }
        internal void Play(string path) { Dispatch(() => Load(path, true)); }

        internal void Stop()
        {
            Dispatch(() =>
            {
                if (!playPending && !playing) return;
                playPending = playing = false;
                if (loaded) player.Stop();
                report("Lyd stoppet");
            });
        }

        public void Dispose() { Dispatch(Close); }

        private void Load(string path, bool play)
        {
            if (player != null && string.Equals(currentPath, path, StringComparison.OrdinalIgnoreCase))
            {
                if (play && loaded) PlayFromStart();
                else if (play) playPending = true;
                return;
            }

            Close();
            if (path == null)
            {
                report("Introlyd slået fra");
                return;
            }
            if (!File.Exists(path))
            {
                ReportError("Lydfilen blev ikke fundet: " + path);
                return;
            }

            var candidate = new MediaPlayer { Volume = 1.0, IsMuted = false };
            player = candidate;
            currentPath = path;
            playPending = play;
            candidate.MediaOpened += delegate
            {
                if (player != candidate) return;
                loaded = true;
                if (playPending) PlayFromStart();
                else report("Lyd klar: " + Path.GetFileName(path));
            };
            candidate.MediaFailed += (sender, error) =>
            {
                if (player != candidate) return;
                Close();
                ReportError(error.ErrorException == null ? "Windows kunne ikke åbne lydfilen." : error.ErrorException.Message);
            };
            candidate.MediaEnded += delegate
            {
                if (player != candidate) return;
                playing = false;
                report("Lyd afspillet: " + Path.GetFileName(path));
            };
            report("Åbner lydfil: " + Path.GetFileName(path));
            candidate.Open(new Uri(path, UriKind.Absolute));
        }

        private void PlayFromStart()
        {
            playPending = false;
            player.Position = TimeSpan.Zero;
            player.Play();
            playing = true;
            report("Afspiller: " + Path.GetFileName(currentPath));
        }

        private void Close()
        {
            var previous = player;
            player = null;
            currentPath = null;
            loaded = playPending = playing = false;
            if (previous != null) previous.Close();
        }

        private void Dispatch(Action action)
        {
            if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;
            dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
            {
                try { action(); }
                catch (Exception error)
                {
                    Close();
                    ReportError(error.Message);
                }
            }));
        }

        private void ReportError(string message)
        {
            string detail = "Lydfejl: " + message;
            report(detail);
            RaceRigIntro.Log(detail);
        }
    }
}
