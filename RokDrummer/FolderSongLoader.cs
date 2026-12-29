using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Un4seen.Bass;
using Un4seen.Bass.AddOn.Mix;

namespace RokDrummer
{
    internal sealed class FolderAudioStem
    {
        public string Path { get; set; }
        public bool IsDrums { get; set; }
        public double DurationSeconds { get; set; }
    }

    internal sealed class FolderSong
    {
        public List<FolderAudioStem> Stems { get; } = new List<FolderAudioStem>();
        public double ChartDelaySeconds { get; set; }
        public bool CanMuteDrums => Stems.Any(s => s.IsDrums) && Stems.Any(s => !s.IsDrums);
    }

    internal static class FolderSongLoader
    {
        // Prefer the same standard formats used by cPlayer; a decoder must be installed.
        private static readonly string[] Extensions = { ".ogg", ".opus", ".wav", ".mp3", ".flac", ".m4a", ".aac" };
        private static readonly Regex SplitStem = new Regex(@"^(drums|guitar|bass|rhythm|keys|keyboard|vocals|backing|crowd)_\d+$", RegexOptions.IgnoreCase);
        private static readonly HashSet<string> StemNames = new HashSet<string>(
            new[] { "song", "drums", "guitar", "bass", "rhythm", "keys", "keyboard", "vocals", "backing", "crowd" },
            StringComparer.OrdinalIgnoreCase);

        public static bool IsFolderSong(string path)
            => Directory.Exists(path) || new[] { ".ini", ".chart", ".mid", ".midi" }
                .Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

        public static LoadedConSong Load(string path)
        {
            string stage = "Finding song.ini";
            string temporaryMidi = null;
            try
            {
                string folder = Directory.Exists(path) ? Path.GetFullPath(path) : Path.GetDirectoryName(Path.GetFullPath(path));
                string[] files = Directory.GetFiles(folder);
                var ini = files.FirstOrDefault(f => Path.GetFileName(f).Equals("song.ini", StringComparison.OrdinalIgnoreCase));
                if (ini == null) throw new FileNotFoundException("Select a song.ini file or a folder containing song.ini.");

                stage = "Reading song metadata";
                var parser = new DTAParser();
                if (!parser.ReadINIFile(ini) || parser.Songs.Count == 0)
                    throw new InvalidDataException("No valid name or artist in song.ini.");
                var metadata = parser.Songs[0];
                if (string.IsNullOrWhiteSpace(metadata.Name)) metadata.Name = Path.GetFileName(folder);
                if (string.IsNullOrWhiteSpace(metadata.Artist)) metadata.Artist = "Unknown Artist";
                var iniValues = File.ReadLines(ini).Select(l => l.Split(new[] { '=' }, 2))
                    .Where(p => p.Length == 2 && !p[0].TrimStart().StartsWith("#") && !p[0].TrimStart().StartsWith(";"))
                    .GroupBy(p => p[0].Trim(), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => Regex.Replace(g.Last()[1], @"\s+[;#].*$", "").Trim().Trim('"'), StringComparer.OrdinalIgnoreCase);
                bool fiveLaneDrums = iniValues.TryGetValue("five_lane_drums", out string five) && (five.Equals("true", StringComparison.OrdinalIgnoreCase) || five == "1");

                stage = "Finding drum chart";
                string chartPath = !Directory.Exists(path) && new[] { ".mid", ".midi", ".chart" }.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)
                    ? Path.GetFullPath(path) : files.FirstOrDefault(f => Path.GetFileName(f).Equals("notes.chart", StringComparison.OrdinalIgnoreCase))
                        ?? files.FirstOrDefault(f => Path.GetFileName(f).Equals("notes.mid", StringComparison.OrdinalIgnoreCase))
                        ?? files.FirstOrDefault(f => Path.GetFileName(f).Equals("notes.midi", StringComparison.OrdinalIgnoreCase));
                if (chartPath == null) throw new FileNotFoundException("notes.mid or notes.chart was not found.");

                var folderSong = new FolderSong { ChartDelaySeconds = metadata.AudioDelay / 1000.0 };
                bool isTextChart = Path.GetExtension(chartPath).Equals(".chart", StringComparison.OrdinalIgnoreCase);
                stage = "Reading drum chart";
                if (isTextChart)
                {
                    temporaryMidi = Path.Combine(Path.GetTempPath(), "RokDrummer-" + Guid.NewGuid().ToString("N") + ".mid");
                    double chartOffset = CloneHeroChart.ConvertToMidi(chartPath, temporaryMidi, out bool hasFifthLane);
                    fiveLaneDrums |= hasFifthLane;
                    // INI delay takes precedence; otherwise honor the .chart Offset in seconds.
                    if (!iniValues.ContainsKey("delay")) folderSong.ChartDelaySeconds = chartOffset;
                    chartPath = temporaryMidi;
                }
                var midi = new MIDIStuff();
                if (!midi.ReadMIDIFile(chartPath, isTextChart, fiveLaneDrums)) throw new InvalidDataException(midi.LastError ?? "Cannot parse drum chart.");
                var tracks = new[] { midi.MIDI_Chart.DrumsX, midi.MIDI_Chart.DrumsH, midi.MIDI_Chart.DrumsM, midi.MIDI_Chart.DrumsE };
                if (!tracks.Any(t => t.ChartedNotes.Count > 0)) throw new InvalidDataException("No playable four-lane drum chart.");
                if (!isTextChart && !fiveLaneDrums && iniValues.TryGetValue("pro_drums", out string pro) && (pro.Equals("false", StringComparison.OrdinalIgnoreCase) || pro == "0"))
                    foreach (var note in tracks.SelectMany(t => t.ChartedNotes)) note.isTom = true;

                stage = "Finding audio stems";
                var candidates = files.Where(f => Extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)
                    && !Path.GetFileNameWithoutExtension(f).StartsWith("preview", StringComparison.OrdinalIgnoreCase)).ToList();
                var selected = candidates.Where(f => StemNames.Contains(Path.GetFileNameWithoutExtension(f))
                    || SplitStem.IsMatch(Path.GetFileNameWithoutExtension(f)))
                    .GroupBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.OrderBy(f => Array.FindIndex(Extensions, ext => ext.Equals(Path.GetExtension(f), StringComparison.OrdinalIgnoreCase))).First())
                    .ToList();
                // A named song/backing track may coexist with instrument stems, but alias duplicates
                // and full-versus-split versions of the same instrument must not play twice.
                foreach (var root in new[] { "drums", "guitar", "bass", "rhythm", "keys", "keyboard", "vocals", "backing", "crowd" })
                    if (selected.Any(f => Path.GetFileNameWithoutExtension(f).StartsWith(root + "_", StringComparison.OrdinalIgnoreCase)))
                        selected.RemoveAll(f => Path.GetFileNameWithoutExtension(f).Equals(root, StringComparison.OrdinalIgnoreCase));
                if (selected.Count == 0 && candidates.Count == 1) selected.Add(candidates[0]);
                if (selected.Count == 0) throw new FileNotFoundException("No supported song audio or named audio stems found.");

                foreach (var file in selected)
                {
                    stage = "Opening " + Path.GetFileName(file);
                    int stream = OpenDecoder(file);
                    try
                    {
                        double seconds = Bass.BASS_ChannelBytes2Seconds(stream, Bass.BASS_ChannelGetLength(stream));
                        if (seconds <= 0 || double.IsNaN(seconds) || double.IsInfinity(seconds))
                            throw new InvalidDataException("Invalid audio duration.");
                        string stem = Path.GetFileNameWithoutExtension(file);
                        folderSong.Stems.Add(new FolderAudioStem
                        {
                            Path = file,
                            DurationSeconds = seconds,
                            IsDrums = stem.Equals("drums", StringComparison.OrdinalIgnoreCase) || stem.StartsWith("drums_", StringComparison.OrdinalIgnoreCase)
                        });
                    }
                    finally { Bass.BASS_StreamFree(stream); }
                }
                metadata.ChannelsDrums = folderSong.Stems.Any(s => s.IsDrums) ? 2 : 0;
                return new LoadedConSong
                {
                    Parser = parser,
                    Metadata = metadata,
                    Midi = midi,
                    FolderSong = folderSong,
                    DurationSeconds = folderSong.Stems.Max(s => s.DurationSeconds)
                };
            }
            catch (Exception ex) { throw new InvalidDataException(stage + ": " + ex.Message, ex); }
            finally { if (temporaryMidi != null) try { File.Delete(temporaryMidi); } catch { } }
        }

        private static readonly HashSet<string> AttemptedPlugins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        internal static int OpenDecoder(string file)
        {
            // BASS handles OGG/MP3/WAV natively. Register optional decoders if available
            // beside the executable, as cPlayer does with its native add-ons.
            string plugin = null;
            switch (Path.GetExtension(file).ToLowerInvariant())
            {
                case ".opus": plugin = "bassopus.dll"; break;
                case ".flac": plugin = "bassflac.dll"; break;
                case ".aac": case ".m4a": plugin = "bass_aac.dll"; break;
            }
            if (plugin != null)
            {
                lock (AttemptedPlugins)
                {
                    string full = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, plugin);
                    if (File.Exists(full) && AttemptedPlugins.Add(full))
                        Bass.BASS_PluginLoad(full);
                }
            }
            int stream = Bass.BASS_StreamCreateFile(file, 0L, 0L, BASSFlag.BASS_STREAM_DECODE | BASSFlag.BASS_SAMPLE_FLOAT);
            if (stream == 0)
                throw new InvalidDataException("BASS could not decode " + Path.GetFileName(file) + ": " + Bass.BASS_ErrorGetCode() +
                    (plugin == null ? "" : ". Check that the matching x86 " + plugin + " is installed."));
            return stream;
        }
    }

    // The mixer always contains the drum stems, even when their volume is zero.
    // That keeps all decoder clocks in sync and permits instantaneous unmuting.
    internal sealed class FolderAudioSession : IDisposable
    {
        private readonly List<int> sources = new List<int>();
        private readonly List<int> drums = new List<int>();
        public int Mixer { get; private set; }
        public int ClockStream { get; private set; }

        public FolderAudioSession(FolderSong song, double time, bool mute)
        {
            try
            {
                Mixer = BassMix.BASS_Mixer_StreamCreate(44100, 2, BASSFlag.BASS_MIXER_END);
                Check(Mixer != 0, "Creating folder song mixer");
                foreach (var stem in song.Stems.OrderByDescending(s => s.DurationSeconds))
                {
                    // At a seek beyond a shorter stem, leave it out of this session;
                    // it will be reattached on a seek back into its duration.
                    if (time >= stem.DurationSeconds) continue;
                    int stream = FolderSongLoader.OpenDecoder(stem.Path);
                    sources.Add(stream);
                    var pos = Bass.BASS_ChannelSeconds2Bytes(stream, time);
                    Check(Bass.BASS_ChannelSetPosition(stream, pos), "Seeking " + Path.GetFileName(stem.Path));
                    Check(BassMix.BASS_Mixer_StreamAddChannel(Mixer, stream, BASSFlag.BASS_DEFAULT), "Mixing " + Path.GetFileName(stem.Path));
                    if (ClockStream == 0) ClockStream = stream;
                    if (stem.IsDrums) drums.Add(stream);
                }
                if (ClockStream == 0) throw new InvalidOperationException("No audio remains at this playback position.");
                SetDrumsMuted(song.CanMuteDrums && mute);
            }
            catch { Dispose(); throw; }
        }

        public void SetDrumsMuted(bool mute)
        {
            foreach (var stream in drums)
                Check(Bass.BASS_ChannelSetAttribute(stream, BASSAttribute.BASS_ATTRIB_VOL, mute ? 0f : 1f), "Setting drum stem volume");
        }

        private static void Check(bool success, string message)
        {
            if (!success) throw new InvalidOperationException(message + ": " + Bass.BASS_ErrorGetCode());
        }

        public void Dispose()
        {
            if (Mixer != 0)
            {
                Bass.BASS_ChannelStop(Mixer);
                Bass.BASS_StreamFree(Mixer);
                Mixer = 0;
            }
            foreach (var stream in sources) Bass.BASS_StreamFree(stream);
            sources.Clear();
            drums.Clear();
            ClockStream = 0;
        }
    }
}



