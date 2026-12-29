using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using NautilusFREE;
using RokDrummer.x360;
using Un4seen.Bass;

namespace RokDrummer
{
    // A fully validated song. Nothing is published to the UI until preparation succeeds.
    internal sealed class LoadedConSong
    {
        public DTAParser Parser { get; set; }
        public SongData Metadata { get; set; }
        public MIDIStuff Midi { get; set; }
        public byte[] AudioData { get; set; }
        public FolderSong FolderSong { get; set; }
        public double DurationSeconds { get; set; }
    }

    internal static class CONLoader
    {
        // The legacy STFS library otherwise insists on read/write access even to extract files.
        private sealed class ReadOnlyPackageIO : DJsIO
        {
            public ReadOnlyPackageIO(Stream stream) : base(stream, true) { }
            protected override bool GetAccessed() => xStream != null && xStream.CanRead && xStream.CanSeek;
        }

        public static LoadedConSong Load(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                throw new FileNotFoundException("Song file not found.", path);

            string stage = "Opening Xbox 360 package";
            string tempMidi = Path.Combine(Path.GetTempPath(), "RokDrummer-" + Guid.NewGuid().ToString("N") + ".mid");
            STFSPackage package = null;
            try
            {
                var parser = new DTAParser();
                byte[] moggBytes;
                SongData song;
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var io = new ReadOnlyPackageIO(stream);
                    {
                        package = new STFSPackage(io);
                        try
                        {
                            if (!package.ParseSuccess) throw new InvalidDataException("Invalid or unsupported STFS package.");
                            stage = "Reading songs.dta";
                            if (!parser.ExtractDTA(package, false) || parser.Songs == null || parser.Songs.Count == 0)
                                throw new InvalidDataException("No valid song metadata was found." +
                                    (parser.ParseWarnings.Count > 0 ? " " + parser.ParseWarnings.Last() : ""));

                            if (parser.Songs.Count != 1)
                                throw new NotSupportedException("This version of Rok Drummer loads one song per package. Please select a single-song CON.");

                            song = parser.Songs[0];
                            if (string.IsNullOrWhiteSpace(song.Artist))
                                song.Artist = "Unknown Artist";
                            if (string.IsNullOrWhiteSpace(song.Name))
                                song.Name = string.IsNullOrWhiteSpace(song.InternalName) ? Path.GetFileNameWithoutExtension(path) : song.InternalName;

                            var candidates = GetSongPaths(song);
                            stage = "Extracting drum MIDI";
                            var midiEntry = FindEntry(package, candidates, ".mid");
                            if (midiEntry == null) throw new FileNotFoundException("The MIDI specified by the DTA was not found in the package.");
                            var midiBytes = midiEntry.Extract();
                            if (midiBytes == null || midiBytes.Length == 0) throw new InvalidDataException("The MIDI is empty or could not be extracted.");
                            File.WriteAllBytes(tempMidi, midiBytes);

                            stage = "Extracting MOGG audio";
                            var mogg = FindEntry(package, candidates, ".mogg");
                            if (mogg == null) throw new FileNotFoundException("The MOGG specified by the DTA was not found in the package.");
                            moggBytes = mogg.Extract();
                            if (moggBytes == null || moggBytes.Length == 0) throw new InvalidDataException("The MOGG is empty or could not be extracted.");
                        }
                        finally
                        {
                            package.CloseIO();
                            package = null;
                        }
                    }
                }

                stage = "Parsing drum chart";
                var midi = new MIDIStuff();
                if (!midi.ReadMIDIFile(tempMidi))
                    throw new InvalidDataException(midi.LastError ?? "The MIDI chart could not be parsed.");
                if (!new[] { midi.MIDI_Chart.DrumsX, midi.MIDI_Chart.DrumsH, midi.MIDI_Chart.DrumsM, midi.MIDI_Chart.DrumsE }
                    .Any(track => track.ChartedNotes.Count > 0))
                    throw new InvalidDataException("This song has no playable drum chart at any difficulty.");

                stage = "Processing MOGG audio";
                var audio = new nTools();
                if (!audio.DecM(moggBytes, false, false, DecryptMode.ToMemory) ||
                    audio.PlayingSongOggData == null || audio.PlayingSongOggData.Length == 0)
                    throw new InvalidDataException("NautilusFREE could not process this MOGG.");

                byte[] audioData = audio.PlayingSongOggData;
                audio.PlayingSongOggData = null;
                stage = "Validating decoded audio";
                double duration = GetDuration(audioData);
                return new LoadedConSong { Parser = parser, Metadata = song, Midi = midi, AudioData = audioData, DurationSeconds = duration };
            }
            catch (Exception ex)
            {
                throw new InvalidDataException(stage + ": " + ex.Message, ex);
            }
            finally
            {
                package?.CloseIO();
                // The MIDI was extracted only for the duration of this operation.
                try { if (File.Exists(tempMidi)) File.Delete(tempMidi); } catch { }
            }
        }

        private static List<string> GetSongPaths(SongData song)
        {
            var paths = new List<string>();
            string dtaPath = (song.FilePath ?? "").Trim().Trim('"', '\'').Replace('\\', '/');
            if (dtaPath.EndsWith(".mid", StringComparison.OrdinalIgnoreCase)) dtaPath = dtaPath.Substring(0, dtaPath.Length - 4);
            if (dtaPath.EndsWith(".mogg", StringComparison.OrdinalIgnoreCase)) dtaPath = dtaPath.Substring(0, dtaPath.Length - 5);
            if (!string.IsNullOrWhiteSpace(dtaPath)) paths.Add(dtaPath);
            if (!string.IsNullOrWhiteSpace(song.InternalName))
                paths.Add("songs/" + song.InternalName + "/" + song.InternalName);
            if (!string.IsNullOrWhiteSpace(song.ShortName))
                paths.Add("songs/" + song.ShortName + "/" + song.ShortName);
            return paths.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static FileEntry FindEntry(STFSPackage package, IEnumerable<string> paths, string extension)
        {
            foreach (var path in paths)
            {
                var entry = package.GetFile(path + extension);
                if (entry != null) return entry;
            }
            return null;
        }

        private static double GetDuration(byte[] data)
        {
            var pinned = GCHandle.Alloc(data, GCHandleType.Pinned);
            int stream = 0;
            try
            {
                stream = Bass.BASS_StreamCreateFile(pinned.AddrOfPinnedObject(), 0L, data.Length,
                    BASSFlag.BASS_STREAM_DECODE | BASSFlag.BASS_SAMPLE_FLOAT);
                if (stream == 0) throw new InvalidDataException("BASS could not open the audio: " + Bass.BASS_ErrorGetCode());
                long length = Bass.BASS_ChannelGetLength(stream);
                if (length <= 0) throw new InvalidDataException("BASS could not determine the audio length: " + Bass.BASS_ErrorGetCode());
                double seconds = Bass.BASS_ChannelBytes2Seconds(stream, length);
                if (seconds <= 0 || double.IsNaN(seconds) || double.IsInfinity(seconds))
                    throw new InvalidDataException("Invalid decoded audio duration.");
                return seconds;
            }
            finally
            {
                if (stream != 0) Bass.BASS_StreamFree(stream);
                pinned.Free();
            }
        }
    }
}


