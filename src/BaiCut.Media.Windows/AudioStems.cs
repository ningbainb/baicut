using System.Runtime.InteropServices;
using BaiCut.Core;
using Vortice.MediaFoundation;
using static Vortice.MediaFoundation.MediaFactory;

namespace BaiCut.Media.Windows;

/// <summary>Optional AAC outputs share the muxer's sample clock. Only touched on the writer thread.</summary>
internal sealed class AudioStems : IDisposable
{
    private readonly Action<string> _warn;
    private readonly string _mic, _system;
    private Stem? _voice, _desktop;
    private bool _complete;

    internal AudioStems(string partial, Action<string> warning)
    {
        _warn = warning;
        _mic = Path.ChangeExtension(partial, ".mic.m4a");
        _system = Path.ChangeExtension(partial, ".system.m4a");
        try
        {
            _voice = new Stem(_mic);
            _desktop = new Stem(_system);
        }
        catch (Exception) { Disable(); }
    }

    private void Disable()
    {
        _complete = false;
        Dispose();
        _warn("独立音轨不可用，录屏保留混合声音。");
    }

    internal void Write(long cursor, int frames, AudioRing? microphone, AudioRing? system,
        Action<long, short[]>? micTest, Action<long, short[]>? systemTest)
    {
        if (_voice == null || _desktop == null) return;
        try
        {
            _voice.Write(cursor, frames, microphone, micTest);
            _desktop.Write(cursor, frames, system, systemTest);
        }
        catch (Exception) { Disable(); }
    }

    internal void Finish()
    {
        if (_voice == null || _desktop == null) return;
        try
        {
            _voice.Finish();
            _desktop.Finish();
            _complete = true;
        }
        catch (Exception) { Disable(); }
        finally { Dispose(); }
    }

    internal void Commit(string screen)
    {
        if (!_complete) return;
        try
        {
            File.Move(_mic, Path.ChangeExtension(screen, ".mic.m4a"));
            File.Move(_system, Path.ChangeExtension(screen, ".system.m4a"));
        }
        catch (Exception) { _warn("混音已保留，分轨文件未能全部重命名。"); }
    }

    public void Dispose()
    {
        _voice?.Dispose();
        _desktop?.Dispose();
        _voice = _desktop = null;
        if (_complete) return;
        foreach (var path in new[] { _mic, _system })
        {
            try { if (File.Exists(path) && new FileInfo(path).Length < 1024) File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private sealed class Stem : IDisposable
    {
        private readonly IMFByteStream _file;
        private readonly IMFSinkWriter _writer;
        private readonly int _stream;
        private readonly short[] _buffer = new short[2048];
        internal Stem(string path)
        {
            _file = MFCreateFile(FileAccessMode.MfAccessModeReadwrite, FileOpenMode.MfOpenModeFailIfExist,
                FileFlags.None, path);
            try
            {
                _writer = MFCreateSinkWriterFromURL(path, _file, null);
                _stream = SessionAudio.AddStream(_writer);
                _writer.BeginWriting();
            }
            catch
            {
                _writer?.Dispose();
                _file.Dispose();
                throw;
            }
        }

        internal void Write(long cursor, int frames, AudioRing? ring, Action<long, short[]>? test)
        {
            if (test != null) test(cursor, _buffer);
            else AudioRing.Mix(ring, null, cursor, _buffer.AsSpan(0, frames * 2));
            using var audio = SessionAudio.MakeSample(_buffer, frames, cursor);
            _writer.WriteSample(_stream, audio);
        }

        internal void Finish() => _writer.Finalize();
        public void Dispose() { _writer.Dispose(); _file.Dispose(); }
    }
}
