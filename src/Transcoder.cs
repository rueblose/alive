using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

namespace AbletonManager
{
    /// <summary>
    /// A lighter copy of a render for the phone on mobile data: AAC at 128 kbps in an .m4a,
    /// about a tenth of a 16-bit WAV and a fifteenth of a 24-bit one. Encoded by Windows
    /// itself — Media Foundation ships an AAC encoder — so there is nothing to download and
    /// no ffmpeg to bundle.
    ///
    /// The copy is made whole, into a cache in the data folder, and then served like any file
    /// (with Range, so the phone can seek). Encoding runs many times faster than real time, so
    /// the first play of a five-minute render waits a few seconds; every play after that is
    /// instant. The render itself is only ever read.
    /// </summary>
    static class Transcoder
    {
        const long CacheLimit = 1024L * 1024 * 1024;     // 1 GB, oldest copies go first

        static string CacheDir { get { return Path.Combine(Settings.Dir, "phone-cache"); } }

        static readonly Dictionary<string, object> _busy = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The formats worth converting: uncompressed, lossless, or ones a phone
        /// cannot play at all.</summary>
        public static bool Worth(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return ext == ".wav" || ext == ".aif" || ext == ".aiff" || ext == ".flac" || ext == ".wma";
        }

        /// <summary>The path of the AAC copy, made if need be; null when Windows could not
        /// make it (the caller then sends the original).</summary>
        public static string Get(string source)
        {
            FileInfo fi;
            try { fi = new FileInfo(source); if (!fi.Exists) return null; }
            catch { return null; }

            // The name carries the size and the time of the source, so a render exported again
            // under the same name gets a fresh copy rather than yesterday's.
            string key = MobileServerId(source) + "-" + fi.Length.ToString(CultureInfo.InvariantCulture)
                       + "-" + fi.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture);
            string target = Path.Combine(CacheDir, key + ".m4a");

            object gate;
            lock (_busy)
            {
                if (!_busy.TryGetValue(target, out gate)) { gate = new object(); _busy[target] = gate; }
            }

            // One encoder per file: Safari asks for the same file two or three times at once.
            lock (gate)
            {
                if (File.Exists(target)) { Touch(target); return target; }
                try
                {
                    Directory.CreateDirectory(CacheDir);
                    string tmp = Path.Combine(CacheDir, key + ".part.m4a");
                    if (File.Exists(tmp)) File.Delete(tmp);
                    DateTime t0 = DateTime.UtcNow;
                    string error = Encode(source, tmp);
                    if (error != null)
                    {
                        try { File.Delete(tmp); } catch { }
                        Diag.Line("transcode: " + Path.GetFileName(source) + ": " + error);
                        return null;
                    }
                    File.Move(tmp, target);
                    Diag.Line("transcode: " + Path.GetFileName(source) + " in "
                              + (int)(DateTime.UtcNow - t0).TotalMilliseconds + " ms");
                    Prune();
                    return target;
                }
                catch (Exception ex)
                {
                    Diag.Line("transcode: " + Path.GetFileName(source) + ": " + ex.Message);
                    return null;
                }
            }
        }

        static string MobileServerId(string path)
        {
            using (System.Security.Cryptography.SHA1 sha = System.Security.Cryptography.SHA1.Create())
            {
                byte[] h = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(path.ToLowerInvariant()));
                return BitConverter.ToString(h, 0, 8).Replace("-", "").ToLowerInvariant();
            }
        }

        static void Touch(string path)
        {
            try { File.SetLastAccessTimeUtc(path, DateTime.UtcNow); File.SetLastWriteTimeUtc(path, DateTime.UtcNow); }
            catch { }
        }

        static void Prune()
        {
            try
            {
                List<FileInfo> files = new List<FileInfo>(new DirectoryInfo(CacheDir).GetFiles("*.m4a"));
                files.Sort(delegate (FileInfo a, FileInfo b) { return b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc); });
                long total = 0;
                foreach (FileInfo f in files)
                {
                    total += f.Length;
                    if (total > CacheLimit && f.Name.IndexOf(".part.", StringComparison.Ordinal) < 0)
                        try { f.Delete(); } catch { }
                }
            }
            catch { }
        }

        // ------------------------------------------------------------------ encoding

        static Guid AudioFormat_PCM = new Guid("00000001-0000-0010-8000-00AA00389B71");
        static Guid AudioFormat_AAC = new Guid("00001610-0000-0010-8000-00AA00389B71");
        static Guid MT_AUDIO_AVG_BYTES_PER_SECOND = new Guid("1aab75c8-cfef-451c-ab95-ac034b8e1731");
        static Guid MT_AUDIO_BLOCK_ALIGNMENT = new Guid("322de230-9eeb-43bd-ab7a-ff412251541d");

        [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)]
        static extern int MFCreateSinkWriterFromURL(string url, IntPtr byteStream, IntPtr attributes,
                                                    out IMFSinkWriter writer);

        /// <summary>Decode with the Source Reader, encode with the Sink Writer; null on
        /// success, otherwise what went wrong.</summary>
        static string Encode(string source, string target)
        {
            if (Mf.MFStartup(Mf.Version, 0) != 0) return "Media Foundation is not available";
            IMFSourceReader reader = null;
            IMFSinkWriter writer = null;
            IMFMediaType pcm = null, actual = null, aac = null;
            try
            {
                int hr = Mf.MFCreateSourceReaderFromURL(source, IntPtr.Zero, out reader);
                if (hr != 0 || reader == null) return "cannot open (0x" + hr.ToString("x8") + ")";
                reader.SetStreamSelection(Mf.AllStreams, false);
                reader.SetStreamSelection(Mf.FirstAudioStream, true);

                IMFMediaType native;
                int nativeRate = 0, nativeCh = 0;
                if (reader.GetNativeMediaType(Mf.FirstAudioStream, 0, out native) == 0 && native != null)
                {
                    native.GetUINT32(ref Mf.MT_AUDIO_SAMPLES_PER_SECOND, out nativeRate);
                    native.GetUINT32(ref Mf.MT_AUDIO_NUM_CHANNELS, out nativeCh);
                    Mf.Release(native);
                }

                // The AAC encoder takes 16-bit PCM at 44.1 or 48 kHz, one or two channels. The
                // Source Reader converts and resamples to that on its own (Windows 8 and later).
                int rate = nativeRate > 0 && nativeRate % 48000 == 0 ? 48000 : 44100;
                int ch = nativeCh == 1 ? 1 : 2;

                if (Mf.MFCreateMediaType(out pcm) != 0) return "no media type";
                pcm.SetGUID(ref Mf.MT_MAJOR_TYPE, ref Mf.MediaType_Audio);
                pcm.SetGUID(ref Mf.MT_SUBTYPE, ref AudioFormat_PCM);
                pcm.SetUINT32(ref Mf.MT_AUDIO_BITS_PER_SAMPLE, 16);
                pcm.SetUINT32(ref Mf.MT_AUDIO_SAMPLES_PER_SECOND, rate);
                pcm.SetUINT32(ref Mf.MT_AUDIO_NUM_CHANNELS, ch);
                pcm.SetUINT32(ref MT_AUDIO_BLOCK_ALIGNMENT, ch * 2);
                pcm.SetUINT32(ref MT_AUDIO_AVG_BYTES_PER_SECOND, rate * ch * 2);
                hr = reader.SetCurrentMediaType(Mf.FirstAudioStream, IntPtr.Zero, pcm);
                if (hr != 0) return "cannot decode to PCM " + rate + "/" + ch + " (0x" + hr.ToString("x8") + ")";
                if (reader.GetCurrentMediaType(Mf.FirstAudioStream, out actual) != 0 || actual == null)
                    return "no output type";

                hr = MFCreateSinkWriterFromURL(target, IntPtr.Zero, IntPtr.Zero, out writer);
                if (hr != 0 || writer == null) return "cannot create the .m4a (0x" + hr.ToString("x8") + ")";

                if (Mf.MFCreateMediaType(out aac) != 0) return "no media type";
                aac.SetGUID(ref Mf.MT_MAJOR_TYPE, ref Mf.MediaType_Audio);
                aac.SetGUID(ref Mf.MT_SUBTYPE, ref AudioFormat_AAC);
                aac.SetUINT32(ref Mf.MT_AUDIO_BITS_PER_SAMPLE, 16);
                aac.SetUINT32(ref Mf.MT_AUDIO_SAMPLES_PER_SECOND, rate);
                aac.SetUINT32(ref Mf.MT_AUDIO_NUM_CHANNELS, ch);
                aac.SetUINT32(ref MT_AUDIO_AVG_BYTES_PER_SECOND, 16000);   // 128 kbps

                int stream;
                hr = writer.AddStream(aac, out stream);
                if (hr != 0) return "AAC encoder refused the format (0x" + hr.ToString("x8") + ")";
                hr = writer.SetInputMediaType(stream, actual, IntPtr.Zero);
                if (hr != 0) return "AAC encoder refused the input (0x" + hr.ToString("x8") + ")";
                hr = writer.BeginWriting();
                if (hr != 0) return "cannot start writing (0x" + hr.ToString("x8") + ")";

                while (true)
                {
                    uint got, flags;
                    long time;
                    IMFSample sample;
                    hr = reader.ReadSample(Mf.FirstAudioStream, 0, out got, out flags, out time, out sample);
                    if (hr != 0) return "decoding failed (0x" + hr.ToString("x8") + ")";
                    if (sample != null)
                    {
                        hr = writer.WriteSample(stream, sample);
                        Mf.Release(sample);
                        if (hr != 0) return "encoding failed (0x" + hr.ToString("x8") + ")";
                    }
                    if ((flags & Mf.EndOfStream) != 0) break;
                }

                hr = writer.Finalize_();
                if (hr != 0) return "cannot finish the .m4a (0x" + hr.ToString("x8") + ")";
                return null;
            }
            finally
            {
                Mf.Release(writer);
                Mf.Release(aac);
                Mf.Release(actual);
                Mf.Release(pcm);
                Mf.Release(reader);
                Mf.MFShutdown();
            }
        }
    }

    [ComImport, Guid("3137f1cd-fe5e-4805-a5d8-fb477448cb3d"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFSinkWriter
    {
        [PreserveSig] int AddStream(IMFMediaType targetType, out int streamIndex);
        [PreserveSig] int SetInputMediaType(int streamIndex, IMFMediaType inputType, IntPtr encodingParameters);
        [PreserveSig] int BeginWriting();
        [PreserveSig] int WriteSample(int streamIndex, IMFSample sample);
        [PreserveSig] int SendStreamTick(int streamIndex, long timestamp);
        [PreserveSig] int PlaceMarker(int streamIndex, IntPtr context);
        [PreserveSig] int NotifyEndOfSegment(int streamIndex);
        [PreserveSig] int Flush(int streamIndex);
        [PreserveSig] int Finalize_();
    }
}
