using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NAudio.Midi;

namespace RokDrummer
{
    // Converts only the drum/tempo/section information needed by Rok Drummer.
    // The temporary MIDI never replaces the original chart.
    internal static class CloneHeroChart
    {
        private sealed class Row
        {
            public int Tick;
            public string Type;
            public string Value;
        }

        private static readonly string[] Difficulties = { "EasyDrums", "MediumDrums", "HardDrums", "ExpertDrums" };

        public static double ConvertToMidi(string path, string destination, out bool hasFifthLane)
        {
            hasFifthLane = false;
            var rows = new Dictionary<string, List<Row>>(StringComparer.OrdinalIgnoreCase);
            string section = "";
            int resolution = 192;
            double offset = 0;
            foreach (var raw in File.ReadLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("//") || line == "{" || line == "}") continue;
                if (line.StartsWith("[") && line.EndsWith("]"))
                {
                    section = line.Substring(1, line.Length - 2).Trim();
                    if (!rows.ContainsKey(section)) rows.Add(section, new List<Row>());
                    continue;
                }
                int equal = line.IndexOf('=');
                if (equal < 0 || !rows.ContainsKey(section)) continue;
                string key = line.Substring(0, equal).Trim();
                string value = line.Substring(equal + 1).Trim();
                if (section.Equals("Song", StringComparison.OrdinalIgnoreCase))
                {
                    if (key.Equals("Resolution", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!int.TryParse(value.Trim('"'), NumberStyles.Integer, CultureInfo.InvariantCulture, out resolution)
                            || resolution <= 0 || resolution > 32767)
                            throw new InvalidDataException("Invalid .chart resolution.");
                    }
                    else if (key.Equals("Offset", StringComparison.OrdinalIgnoreCase))
                        double.TryParse(value.Trim('"'), NumberStyles.Float, CultureInfo.InvariantCulture, out offset);
                    continue;
                }
                if (!int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out int tick) || tick < 0) continue;
                var parts = value.Split(new[] { ' ', '\t' }, 2, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 2) rows[section].Add(new Row { Tick = tick, Type = parts[0], Value = parts[1].Trim() });
            }

            var midi = new MidiEventCollection(1, resolution);
            var tempo = new List<MidiEvent>();
            var events = new List<MidiEvent> { new TextEvent("EVENTS", MetaEventType.SequenceTrackName, 0) };
            var drums = new List<MidiEvent> { new TextEvent("PART DRUMS", MetaEventType.SequenceTrackName, 0) };
            foreach (var row in GetRows(rows, "SyncTrack"))
            {
                var values = Numbers(row.Value);
                if (row.Type == "B" && values.Length > 0 && values[0] > 0)
                {
                    var us = (int)Math.Round(60000000000.0 / values[0]);
                    if (us > 0 && us <= 0xFFFFFF) tempo.Add(new NAudio.Midi.TempoEvent(us, row.Tick));
                }
                else if (row.Type == "TS" && values.Length > 0 && values[0] > 0 && values[0] <= 255)
                {
                    int denominator = values.Length > 1 ? values[1] : 2;
                    if (denominator >= 0 && denominator <= 7)
                        tempo.Add(new TimeSignatureEvent((long)row.Tick, values[0], denominator, 24, 8));
                }
            }
            foreach (var row in GetRows(rows, "Events").Where(x => x.Type == "E"))
            {
                string value = row.Value.Trim('"');
                if (value.StartsWith("section ", StringComparison.OrdinalIgnoreCase))
                    events.Add(new TextEvent("[" + value + "]", MetaEventType.TextEvent, row.Tick));
            }

            // Shared solo/overdrive markers use the highest populated difficulty.
            var markerRows = Difficulties.Reverse().Select(d => GetRows(rows, d))
                .FirstOrDefault(r => r.Any(x => x.Type == "N" && Numbers(x.Value).Length > 0 &&
                    (Numbers(x.Value)[0] >= 0 && Numbers(x.Value)[0] <= 5 || Numbers(x.Value)[0] == 32)));
            if (markerRows != null)
            {
                int solo = -1;
                foreach (var row in markerRows.OrderBy(x => x.Tick))
                {
                    var values = Numbers(row.Value);
                    if (row.Type == "S" && values.Length > 1 && values[0] == 2)
                        AddNote(drums, row.Tick, 116, Math.Max(1, values[1]), 100);
                    else if (row.Type == "E")
                    {
                        string evt = row.Value.Trim('"');
                        if (evt.Equals("solo", StringComparison.OrdinalIgnoreCase)) solo = row.Tick;
                        else if (evt.Equals("soloend", StringComparison.OrdinalIgnoreCase) && solo >= 0)
                        {
                            AddNote(drums, solo, 103, Math.Max(1, row.Tick - solo), 100);
                            solo = -1;
                        }
                    }
                }
            }

            for (int difficulty = 0; difficulty < Difficulties.Length; difficulty++)
            {
                int basePitch = 60 + difficulty * 12;
                foreach (var group in GetRows(rows, Difficulties[difficulty]).Where(r => r.Type == "N").GroupBy(r => r.Tick))
                {
                    var pitches = new HashSet<int>(group.Select(r => Numbers(r.Value)).Where(n => n.Length > 0).Select(n => n[0]));
                    if (pitches.Contains(5)) hasFifthLane = true;
                    for (int lane = 0; lane <= 5; lane++)
                    {
                        if (!pitches.Contains(lane) && !(lane == 0 && pitches.Contains(32))) continue;
                        bool tom = lane >= 2 && !pitches.Contains(lane + 64);
                        // Private conversion convention: velocity 101 marks a tom, 100 a cymbal/pad.
                        // This avoids mixing tom/cymbal flags across difficulties at the same tick.
                        AddNote(drums, group.Key, basePitch + lane, 1, tom ? 101 : 100);
                    }
                }
            }

            if (drums.OfType<NoteOnEvent>().All(n => n.NoteNumber >= 103))
                throw new InvalidDataException("No playable four-lane drum notes found in notes.chart.");

            AddTrack(midi, tempo);
            AddTrack(midi, events);
            AddTrack(midi, drums);
            MidiFile.Export(destination, midi);
            return double.IsNaN(offset) || double.IsInfinity(offset) ? 0 : offset;
        }

        private static List<Row> GetRows(Dictionary<string, List<Row>> rows, string section)
            => rows.TryGetValue(section, out var result) ? result : new List<Row>();

        private static int[] Numbers(string text)
        {
            var result = new List<int>();
            foreach (var token in text.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n)) break;
                result.Add(n);
            }
            return result.ToArray();
        }

        private static void AddNote(List<MidiEvent> track, int tick, int pitch, int length, int velocity)
        {
            var note = new NoteOnEvent(tick, 10, pitch, velocity, length);
            track.Add(note);
            track.Add(note.OffEvent);
        }

        private static void AddTrack(MidiEventCollection midi, List<MidiEvent> track)
        {
            var sorted = track.OrderBy(e => e.AbsoluteTime)
                .ThenBy(e => e.CommandCode == MidiCommandCode.NoteOff ? 0 : 1).ToList();
            sorted.Add(new MetaEvent(MetaEventType.EndTrack, 0, sorted.Count == 0 ? 0 : sorted.Last().AbsoluteTime + 1));
            midi.AddTrack(sorted);
        }
    }
}


