using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using NAudio.Midi;

namespace RokDrummer
{
    class MIDIStuff
    {
        private int TicksPerQuarter;
        private List<TempoEvent> TempoEvents;
        private MidiFile MIDIFile;
        public MIDIChart MIDI_Chart;
        private long LengthLong;
        public List<PracticeSection> PracticeSessions;
        public IReadOnlyList<HighwayBeat> HighwayBeats { get; private set; } = Array.Empty<HighwayBeat>();
        public string LastError { get; private set; }
        private const int DRUM_SOLO = 103;
        private const int DRUM_FILL = 120;
        private const int DRUM_OD = 116;

        public void Initialize()
        {
            MIDI_Chart = new MIDIChart();
            MIDI_Chart.Initialize();
            PracticeSessions = new List<PracticeSection>();
            HighwayBeats = Array.Empty<HighwayBeat>();
            LastError = null;
        }

        public bool ReadMIDIFile(string midi, bool cloneHeroChart = false, bool fiveLaneDrums = false)
        {
            Initialize();
            LengthLong = 0;
            MIDIFile = null;
            try
            {
                if (!File.Exists(midi)) throw new FileNotFoundException("MIDI file not found.", midi);
                MIDIFile = new NemoTools().NemoLoadMIDI(midi);
                if (MIDIFile == null) throw new InvalidDataException("MIDI parser returned no data.");
                TicksPerQuarter = MIDIFile.DeltaTicksPerQuarterNote;
                if (TicksPerQuarter <= 0) throw new InvalidDataException("Invalid MIDI resolution.");
                BuildTempoList();
                IList<MidiEvent> drumTrack = null;
                int drumPriority = 0;
                for (var i = 0; i < MIDIFile.Events.Tracks; i++)
                {
                    var track = MIDIFile.Events[i];
                    if (track == null || track.Count == 0) continue;
                    LengthLong = Math.Max(LengthLong, track[track.Count - 1].AbsoluteTime);
                    var trackname = track.OfType<TextEvent>()
                        .FirstOrDefault(x => x.MetaEventType == MetaEventType.SequenceTrackName)?.Text?.Trim();
                    int priority = string.Equals(trackname, "PART DRUMS", StringComparison.OrdinalIgnoreCase) ? 3 :
                        string.Equals(trackname, "PART DRUMS_2X", StringComparison.OrdinalIgnoreCase) ? 2 :
                        string.Equals(trackname, "DRUMS", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                    if (priority > drumPriority)
                    {
                        drumTrack = track;
                        drumPriority = priority;
                    }
                    if (string.Equals(trackname, "EVENTS", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (var note in track)
                        {
                            switch (note.CommandCode)
                            {
                                case MidiCommandCode.MetaEvent:
                                    var section_event = (MetaEvent)note;
                                    if (section_event.MetaEventType != MetaEventType.Lyric &&
                                        section_event.MetaEventType != MetaEventType.TextEvent)
                                    {
                                        continue;
                                    }
                                    if (section_event.ToString().Contains("[section "))
                                    {
                                        var index = section_event.ToString().IndexOf("[", StringComparison.Ordinal);
                                        var new_section = section_event.ToString().Substring(index, section_event.ToString().Length - index);
                                        new_section = new_section.Replace("section ", "prc_");
                                        new_section = new_section.Replace("guitar", "gtr");
                                        new_section = new_section.Replace("practice_outro", "outro");
                                        new_section = new_section.Replace("big_rock_ending", "bre");
                                        new_section = new_section.Replace(" ", "_").Replace("-", "").Replace("!", "").Replace("?", "");
                                        GetPracticeSession(new_section, section_event.AbsoluteTime);
                                    }
                                    else if (section_event.ToString().Contains("[prc_"))
                                    {
                                        GetPracticeSession(section_event.ToString(), section_event.AbsoluteTime);
                                    }
                                    break;
                            }
                        }
                    }
                }
                if (drumTrack != null)
                {
                    GetDiscoFlips(drumTrack);
                    GetToms(drumTrack);
                    MIDI_Chart.DrumsX.Overdrive = GetSpecialMarker(drumTrack, DRUM_OD);
                    MIDI_Chart.DrumsX.Solos = GetSpecialMarker(drumTrack, DRUM_SOLO);
                    MIDI_Chart.DrumsX.Fills = GetSpecialMarker(drumTrack, DRUM_FILL);
                    foreach (var chart in new[] { MIDI_Chart.DrumsX, MIDI_Chart.DrumsH, MIDI_Chart.DrumsM, MIDI_Chart.DrumsE })
                    {
                        chart.Toms = MIDI_Chart.DrumsX.Toms;
                        chart.Overdrive = MIDI_Chart.DrumsX.Overdrive;
                        chart.Solos = MIDI_Chart.DrumsX.Solos;
                        chart.Fills = MIDI_Chart.DrumsX.Fills;
                        CheckMIDITrack(drumTrack, chart.ValidNotes, out var notes, true, cloneHeroChart, fiveLaneDrums);
                        chart.ChartedNotes = notes;
                        chart.Sort();
                    }
                }
                MIDI_Chart.AverageBPM = AverageBPM();
                PracticeSessions.Sort((a, b) => a.SectionStart.CompareTo(b.SectionStart));
                BuildHighwayBeats();
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message + (ex.InnerException == null ? "" : " " + ex.InnerException.Message);
                return false;
            }
        }

        private void BuildHighwayBeats()
        {
            var beats = new List<HighwayBeat>();
            if (MIDIFile == null || TicksPerQuarter <= 0 || MIDIFile.Events.Tracks == 0)
            {
                HighwayBeats = beats;
                return;
            }

            // NAudio exposes the denominator as a power of two, not its actual value.
            var signatures = Enumerable.Range(0, MIDIFile.Events.Tracks)
                .SelectMany(i => MIDIFile.Events[i].OfType<TimeSignatureEvent>())
                .OrderBy(s => s.AbsoluteTime)
                .GroupBy(s => s.AbsoluteTime)
                .Select(group => group.Last())
                .ToList();

            long endTick = LengthLong;
            for (int i = 0; i < MIDIFile.Events.Tracks; i++)
            {
                var events = MIDIFile.Events[i];
                if (events.Count > 0)
                    endTick = Math.Max(endTick, events[events.Count - 1].AbsoluteTime);
            }

            // Include a few beats after the final event so interpolation doesn't freeze early.
            endTick += 4L * TicksPerQuarter;
            int signatureIndex = 0;
            int numerator = 4;
            long beatTicks = TicksPerQuarter;
            int beatInMeasure = 0;
            long tick = 0;

            while (tick <= endTick && beats.Count < 1000000)
            {
                while (signatureIndex < signatures.Count && signatures[signatureIndex].AbsoluteTime <= tick)
                {
                    var signature = signatures[signatureIndex++];
                    numerator = Math.Max(1, signature.Numerator);
                    int exponent = Math.Max(0, Math.Min(8, signature.Denominator));
                    beatTicks = Math.Max(1L, (long)Math.Round(TicksPerQuarter * 4.0 / (1 << exponent)));
                    beatInMeasure = 0;
                }

                beats.Add(new HighwayBeat(GetRealtime(tick), beatInMeasure == 0));
                long nextTick = tick + beatTicks;
                // A change of time signature begins a new measure at its actual tick.
                if (signatureIndex < signatures.Count && signatures[signatureIndex].AbsoluteTime < nextTick)
                    nextTick = signatures[signatureIndex].AbsoluteTime;

                tick = nextTick;
                beatInMeasure = (beatInMeasure + 1) % numerator;
            }

            // Publish only the finished list; parsing happens on the background worker.
            HighwayBeats = beats;
        }

        private void GetDiscoFlips(IEnumerable<MidiEvent> track)
        {
            foreach (var midiEvent in track.Where(midiEvent => midiEvent.CommandCode == MidiCommandCode.MetaEvent).Where(midiEvent => midiEvent.ToString().Contains("mix 3 drums")))
            {
                if (midiEvent.ToString().Contains("d]"))
                {
                    MIDI_Chart.DiscoFlips.Add(new SpecialMarker { MarkerBegin = GetRealtime(midiEvent.AbsoluteTime), MarkerEnd = -1.0 });
                }
                else
                {
                    if (MIDI_Chart.DiscoFlips.Any() && MIDI_Chart.DiscoFlips[MIDI_Chart.DiscoFlips.Count - 1].MarkerEnd == -1.0)
                    {
                        MIDI_Chart.DiscoFlips[MIDI_Chart.DiscoFlips.Count - 1].MarkerEnd = GetRealtime(midiEvent.AbsoluteTime);
                    }
                }
            }
        }

        private void GetToms(IList<MidiEvent> track)
        {
            var ValidToms = new List<int> { 110, 111, 112 };
            for (var z = 0; z < track.Count(); z++)
            {
                try
                {
                    var notes = track[z];
                    if (notes.AbsoluteTime > LengthLong)
                    {
                        LengthLong = notes.AbsoluteTime;
                    }
                    if (notes.CommandCode != MidiCommandCode.NoteOn) continue;
                    var note = (NoteOnEvent)notes;
                    if (note.Velocity <= 0 || !ValidToms.Contains(note.NoteNumber)) continue;
                    var time = GetRealtime(note.AbsoluteTime);
                    var end = GetRealtime(note.AbsoluteTime + GetSafeNoteLength(note));
                    var length = Math.Max(0, end - time);
                    var n = new MIDINote
                    {
                        NoteStart = time,
                        NoteLength = length,
                        NoteEnd = end,
                        NoteNumber = note.NoteNumber,
                        isTom = true
                    };
                    MIDI_Chart.DrumsX.Toms.Add(n);
                }
                catch (Exception)
                { }
            }
        }

        private static int GetSafeNoteLength(NoteOnEvent note)
        {
            return note.OffEvent == null ? 1 : Math.Max(1, note.NoteLength);
        }

        private List<SpecialMarker> GetSpecialMarker(IEnumerable<MidiEvent> track, int marker_note)
        {
            return (from notes in track where notes.CommandCode == MidiCommandCode.NoteOn select (NoteOnEvent)notes into note where note.Velocity > 0 && note.NoteNumber == marker_note let time = GetRealtime(note.AbsoluteTime) let end = GetRealtime(note.AbsoluteTime + GetSafeNoteLength(note)) select new SpecialMarker { MarkerBegin = time, MarkerEnd = end }).ToList();
        }

        private void GetPracticeSession(string session, long start_time)
        {
            var index = session.IndexOf("[", StringComparison.Ordinal);
            if (index < 0) return;
            session = session.Substring(index, session.Length - index).Replace("[", "").Replace("]", "").Replace("{", "").Replace("}", "").Trim();
            if (File.Exists(Application.StartupPath + "\\bin\\sections"))
            {
                var sr = new StreamReader(Application.StartupPath + "\\bin\\sections");
                while (sr.Peek() >= 0)
                {
                    var line = sr.ReadLine();
                    line = line.Replace("(", "").Replace(")", "");
                    var i = line.IndexOf("\"", StringComparison.Ordinal);
                    if (i < 0) continue;
                    var prc = line.Substring(0, i).Trim();
                    if (prc != session) continue;
                    session = line.Substring(i, line.Length - i).Replace("\"", "").Trim();
                    session = session.Replace("Gtr", "Guitar");
                    var myTI = new CultureInfo("en-US", false).TextInfo;
                    session = myTI.ToTitleCase(session);
                    break;
                }
                sr.Dispose();
            }
            var practice = new PracticeSection
            {
                SectionStart = GetRealtime(start_time),
                SectionName = "[" + session.Replace("prc", "").Replace("_", " ").Trim() + "]"
            };
            PracticeSessions.Add(practice);
        }

        private void CheckMIDITrack(IList<MidiEvent> track, ICollection<int> valid_notes, out List<MIDINote> output, bool isDrums = false, bool cloneHeroChart = false, bool fiveLaneDrums = false)
        {
            output = new List<MIDINote>();
            int highestLane = valid_notes.Count > 0 ? valid_notes.Max() : -1;
            for (var z = 0; z < track.Count(); z++)
            {
                try
                {
                    var notes = track[z];
                    if (notes.AbsoluteTime > LengthLong)
                    {
                        LengthLong = notes.AbsoluteTime;
                    }
                    if (notes.CommandCode != MidiCommandCode.NoteOn) continue;
                    var note = (NoteOnEvent)notes;
                    if (note.Velocity <= 0) continue;
                    int noteNumber = note.NoteNumber;
                    bool fifthLane = isDrums && fiveLaneDrums && highestLane >= 0 && noteNumber == highestLane + 1;
                    if (fifthLane) noteNumber = highestLane; // Fold fifth lane onto green.
                    // Expert double-kick notes use the same kick lane in Rok Drummer.
                    if (noteNumber == 95 && valid_notes.Contains(96)) noteNumber = 96;
                    if (!valid_notes.Contains(noteNumber)) continue;
                    var time = GetRealtime(note.AbsoluteTime);
                    var end = GetRealtime(note.AbsoluteTime + GetSafeNoteLength(note));
                    var length = Math.Max(0, end - time);
                    if (isDrums && MIDI_Chart.DiscoFlips.Any() && (noteNumber == 97 || noteNumber == 98))
                    {
                        if (MIDI_Chart.DiscoFlips.Where(flip => flip.MarkerBegin <= time).Any(flip => flip.MarkerEnd > time || flip.MarkerEnd == -1.0))
                        {
                            noteNumber = noteNumber == 97 ? 98 : 97;
                        }
                    }
                    var isTom = cloneHeroChart ? note.Velocity == 101 : MIDI_Chart.DrumsX.Toms.Where(tom => tom.NoteStart <= time).Where(tom => tom.NoteEnd >= time).Any(tom => (tom.NoteNumber - noteNumber) % 12 == 0);
                    // Five-lane import: use the original green pitch as a cymbal,
                    // and the fifth pitch as a green tom; blue remains a tom.
                    if (isDrums && fiveLaneDrums)
                    {
                        int lane = noteNumber - (highestLane - 4);
                        isTom = lane == 3 || fifthLane;
                    }
                    var hasOD = MIDI_Chart.DrumsX.Overdrive.Where(OD => OD.MarkerBegin <= time).Any(OD => OD.MarkerEnd >= end);
                    var n = new MIDINote
                    {
                        NoteStart = time,
                        NoteLength = length,
                        NoteEnd = end,
                        NoteNumber = noteNumber,
                        isTom = isTom,
                        hasOD = hasOD
                    };
                    output.Add(n);
                }
                catch (Exception)
                { }
            }
        }

        private double GetRealtime(long absdelta)
        {
            var low = 0;
            var high = TempoEvents.Count;
            while (low < high)
            {
                int mid = low + (high - low) / 2;
                if (TempoEvents[mid].AbsoluteTime <= absdelta) low = mid + 1;
                else high = mid;
            }
            var tempo = low == 0 ? null : TempoEvents[low - 1];
            double bpm = tempo?.BPM ?? 120.0;
            double time = tempo?.RealTime ?? 0.0;
            long delta = absdelta - (tempo?.AbsoluteTime ?? 0L);
            return Math.Round((time + delta / (double)TicksPerQuarter * 60000.0 / bpm) / 1000.0, 5);
        }

        private void BuildTempoList()
        {
            var currentbpm = 120.00;
            var realtime = 0.0;
            long previousTick = 0;
            TempoEvents = new List<TempoEvent>();
            var changes = Enumerable.Range(0, MIDIFile.Events.Tracks)
                .SelectMany(i => MIDIFile.Events[i].OfType<NAudio.Midi.TempoEvent>())
                .Where(t => t.MicrosecondsPerQuarterNote > 0)
                .OrderBy(t => t.AbsoluteTime)
                .GroupBy(t => t.AbsoluteTime)
                .Select(group => group.First());
            foreach (var tempo in changes)
            {
                realtime += (tempo.AbsoluteTime - previousTick) / (double)TicksPerQuarter * 60000.0 / currentbpm;
                previousTick = tempo.AbsoluteTime;
                currentbpm = 60000000.0 / tempo.MicrosecondsPerQuarterNote;
                var tempo_event = new TempoEvent
                {
                    AbsoluteTime = tempo.AbsoluteTime,
                    RealTime = realtime,
                    BPM = currentbpm
                };
                TempoEvents.Add(tempo_event);
            }
        }

        private double AverageBPM()
        {
            var total_bpm = 0.0;
            var last = 0.0;
            var bpm = 120.0;
            double difference;
            var LengthSeconds = GetRealtime(LengthLong);
            if (LengthSeconds <= 0.0)
            {
                return TempoEvents.Count == 0 ? 120.0 : Math.Round(TempoEvents.Average(tempo => tempo.BPM), 2);
            }
            foreach (var tempo in TempoEvents)
            {
                var current = GetRealtime(tempo.AbsoluteTime);
                difference = current - last;
                last = GetRealtime(tempo.AbsoluteTime);
                if (difference <= 0.0)
                {
                    bpm = tempo.BPM;
                    continue;
                }
                total_bpm += bpm * (difference / LengthSeconds);
                bpm = tempo.BPM;
            }
            difference = LengthSeconds - last;
            total_bpm += bpm * (difference / LengthSeconds);
            if (total_bpm == 0)
            {
                total_bpm = bpm;
            }
            return Math.Round(total_bpm, 2);
        }
    }

    internal sealed class HighwayBeat
    {
        public double TimeSeconds { get; }
        public bool IsMeasure { get; }

        public HighwayBeat(double timeSeconds, bool isMeasure)
        {
            TimeSeconds = timeSeconds;
            IsMeasure = isMeasure;
        }
    }

    public class MIDITrack
    {
        public string Name { get; set; }
        public List<int> ValidNotes { get; set; }
        public List<MIDINote> ChartedNotes { get; set; }
        public List<MIDINote> Toms { get; set; }
        public List<SpecialMarker> Solos { get; set; }
        public List<SpecialMarker> Overdrive { get; set; }
        public List<SpecialMarker> Fills { get; set; }
        public void Sort()
        {
            ChartedNotes.Sort((a, b) => a.NoteStart.CompareTo(b.NoteStart));
            Solos.Sort((a, b) => a.MarkerBegin.CompareTo(b.MarkerBegin));
            Overdrive.Sort((a, b) => a.MarkerBegin.CompareTo(b.MarkerBegin));
            Fills.Sort((a, b) => a.MarkerBegin.CompareTo(b.MarkerBegin));
            Toms.Sort((a, b) => a.NoteStart.CompareTo(b.NoteStart));
        }
        public void Initialize()
        {
            ChartedNotes = new List<MIDINote>();
            Toms = new List<MIDINote>();
            Solos = new List<SpecialMarker>();
            Overdrive = new List<SpecialMarker>();
            Fills = new List<SpecialMarker>();
        }
    }

    public class MIDIChart
    {
        public MIDITrack DrumsX { get; set; }
        public MIDITrack DrumsH { get; set; }
        public MIDITrack DrumsM { get; set; }
        public MIDITrack DrumsE { get; set; }
        public double AverageBPM { get; set; }
        public List<SpecialMarker> DiscoFlips;
        public void Initialize()
        {
            DrumsX = new MIDITrack { Name = "Expert", ValidNotes = new List<int> { 100, 99, 98, 97, 96 } };
            DrumsH = new MIDITrack { Name = "Hard", ValidNotes = new List<int> { 88, 87, 86, 85, 84 } };
            DrumsM = new MIDITrack { Name = "Medium", ValidNotes = new List<int> { 76, 75, 74, 73, 72 } };
            DrumsE = new MIDITrack { Name = "Easy", ValidNotes = new List<int> { 64, 63, 62, 61, 60 } };
            DrumsX.Initialize();
            DrumsH.Initialize();
            DrumsM.Initialize();
            DrumsE.Initialize();
            DiscoFlips = new List<SpecialMarker>();
            AverageBPM = 0.0;
        }
    }

    public class MIDINote
    {
        public int NoteNumber { get; set; }
        public double NoteStart { get; set; }
        public double NoteEnd { get; set; }
        public double NoteLength { get; set; }
        public Color NoteColor { get; set; }
        public bool isTom { get; set; }
        public bool hasOD { get; set; }
        public bool Played { get; set; }
        public bool Stopped { get; set; }
    }

    public class TempoEvent
    {
        public long AbsoluteTime { get; set; }
        public double RealTime { get; set; }
        public double BPM { get; set; }
    }

    public class PracticeSection
    {
        public double SectionStart { get; set; }
        public string SectionName { get; set; }
    }

    public class SpecialMarker
    {
        public double MarkerBegin { get; set; }
        public double MarkerEnd { get; set; }
    }
}




