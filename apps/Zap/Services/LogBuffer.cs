using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Unison.Socket.Abstractions;

namespace Zap
{
    // The app's log: the last lines in memory for the diagnostics screen, and the same lines in a file (zap.log in the app's
    // own folder) so a failure can still be read after the app was closed. Never the content of messages.
    // Written in batches a few seconds apart (a write per line would wear the phone and slow the connection), kept under
    // ~300 KB by dropping the oldest half.
    internal sealed class LogBuffer : ISocketLog
    {
        private const int Max = 400;
        private const long FileLimit = 300 * 1024, FileKeep = 150 * 1024;
        private readonly ConcurrentQueue<string> _lines = new ConcurrentQueue<string>();
        private readonly ConcurrentQueue<string> _unwritten = new ConcurrentQueue<string>();
        private readonly object _fileGate = new object();
        private readonly List<string> _failed = new List<string>();   // lines taken but not yet in the file (under _fileGate)
        private readonly string _path;
        private int _flushScheduled;

        public LogBuffer()
        {
            try { _path = System.IO.Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, "zap.log"); }
            catch (Exception) { _path = null; }
            _unwritten.Enqueue(string.Empty);
            _unwritten.Enqueue("---- arranque " + DateTime.Now.ToString("dd/MM HH:mm:ss") + " ----");
        }

        public void Trace(string message) { }

        // the detail of a group send (who gets the key, which identity signs) is kept: it is what tells why a group did not get a message
        public void Debug(string message) { if (message != null && (message.StartsWith("[Send] Group", StringComparison.Ordinal) || message.StartsWith("[Send] Distributed", StringComparison.Ordinal))) Add("envio", message, null); }

        public void Info(string message) { Add("info", message, null); }

        public void Warn(string message, Exception error = null) { Add("aviso", message, error); }

        public void Error(string message, Exception error = null) { Add("ERRO", message, error); }

        /// <summary>This run's lines, from memory.</summary>
        public string Dump()
        {
            return string.Join("\n", _lines.ToArray());
        }

        /// <summary>The file: earlier runs too, at most the last <paramref name="maxChars"/> characters.</summary>
        public string FromFile(int maxChars)
        {
            Flush();
            if (_path == null) return string.Empty;
            try
            {
                string text;
                lock (_fileGate) text = System.IO.File.Exists(_path) ? System.IO.File.ReadAllText(_path) : string.Empty;
                if (text.Length <= maxChars) return text;
                text = text.Substring(text.Length - maxChars);
                int cut = text.IndexOf('\n');
                return cut >= 0 ? text.Substring(cut + 1) : text;
            }
            catch (Exception) { return string.Empty; }
        }

        /// <summary>Writes what is waiting now (on suspend, and before the file is read).</summary>
        public void Flush()
        {
            if (_path == null) return;
            // taken from the queue inside the lock, so two flushes never split the lines between them (out of order); a batch
            // the file refused stays for the next flush instead of being lost
            lock (_fileGate)
            {
                string line;
                while (_unwritten.TryDequeue(out line)) _failed.Add(line);
                if (_failed.Count == 0) return;
                try
                {
                    System.IO.File.AppendAllText(_path, string.Join("\n", _failed) + "\n");
                    _failed.Clear();
                    System.IO.FileInfo info = new System.IO.FileInfo(_path);
                    if (info.Length > FileLimit)
                    {
                        string all = System.IO.File.ReadAllText(_path);
                        string keep = all.Substring(Math.Max(0, all.Length - (int)FileKeep));
                        int cut = keep.IndexOf('\n');
                        System.IO.File.WriteAllText(_path, cut >= 0 ? keep.Substring(cut + 1) : keep);
                    }
                }
                catch (Exception)
                {
                    // kept for the next try, but never more than the memory list holds
                    if (_failed.Count > Max) _failed.RemoveRange(0, _failed.Count - Max);
                }
            }
        }

        private void Add(string level, string message, Exception error)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(DateTime.Now.ToString("HH:mm:ss")).Append(' ').Append(level).Append(": ").Append(message);
            if (error != null)
            {
                Exception root = error;
                while (root.InnerException != null) root = root.InnerException;
                sb.Append(" | ").Append(root.GetType().Name).Append(": ").Append(root.Message);
            }

            string text = sb.ToString();
            _lines.Enqueue(text);
            string ignored;
            while (_lines.Count > Max && _lines.TryDequeue(out ignored)) { }

            _unwritten.Enqueue(text);
            ScheduleFlush(level == "ERRO" || level == "aviso" ? 1 : 5);
        }

        private void ScheduleFlush(int seconds)
        {
            if (_path == null || System.Threading.Interlocked.Exchange(ref _flushScheduled, 1) == 1) return;
            Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(seconds)).ConfigureAwait(false);
                System.Threading.Interlocked.Exchange(ref _flushScheduled, 0);
                Flush();
            });
        }
    }
}
