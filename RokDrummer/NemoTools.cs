using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using NAudio.Midi;
using Un4seen.Bass;

namespace RokDrummer
{
    public class NemoTools
    {
        public float[,] GetChannelMatrix(SongData song, int chans, string stems)
        {
            //initialize matrix
            //matrix must be float[output_channels, input_channels]
            var matrix = new float[2, chans];
            var ArrangedChannels = ArrangeStreamChannels(chans, true);
            int drumStart = Math.Max(0, song.ChannelsDrumsStart);
            if (song.ChannelsDrums > 0 && (stems.Contains("drums") || stems.Contains("allstems")))
            {
                //for drums it's a bit tricky because of the possible combinations
                switch (song.ChannelsDrums)
                {
                    case 1:
                        matrix = DoMatrixPanning(song, matrix, ArrangedChannels, 1, drumStart);
                        break;
                    case 2:
                        //stereo kit
                        matrix = DoMatrixPanning(song, matrix, ArrangedChannels, 2, drumStart);
                        break;
                    case 3:
                        //mono kick
                        matrix = DoMatrixPanning(song, matrix, ArrangedChannels, 1, drumStart);
                        //stereo kit
                        matrix = DoMatrixPanning(song, matrix, ArrangedChannels, 2, drumStart + 1);
                        break;
                    case 4:
                        //mono kick
                        matrix = DoMatrixPanning(song, matrix, ArrangedChannels, 1, drumStart);
                        //mono snare
                        matrix = DoMatrixPanning(song, matrix, ArrangedChannels, 1, drumStart + 1);
                        //stereo kit
                        matrix = DoMatrixPanning(song, matrix, ArrangedChannels, 2, drumStart + 2);
                        break;
                    case 5:
                        //mono kick
                        matrix = DoMatrixPanning(song, matrix, ArrangedChannels, 1, drumStart);
                        //stereo snare
                        matrix = DoMatrixPanning(song, matrix, ArrangedChannels, 2, drumStart + 1);
                        //stereo kit
                        matrix = DoMatrixPanning(song, matrix, ArrangedChannels, 2, drumStart + 3);
                        break;
                    case 6:
                        //stereo kick
                        matrix = DoMatrixPanning(song, matrix, ArrangedChannels, 2, drumStart);
                        //stereo snare
                        matrix = DoMatrixPanning(song, matrix, ArrangedChannels, 2, drumStart + 2);
                        //stereo kit
                        matrix = DoMatrixPanning(song, matrix, ArrangedChannels, 2, drumStart + 4);
                        break;
                    default:
                        // Unusual layouts: retain all declared drum channels instead of dropping them.
                        matrix = DoMatrixPanning(song, matrix, ArrangedChannels, song.ChannelsDrums, drumStart);
                        break;
                }
            }
            //var channel = song.ChannelsDrums;
            if (song.ChannelsBass > 0 && (stems.Contains("bass") || stems.Contains("allstems")))
            {
                matrix = DoMatrixPanning(song, matrix, ArrangedChannels, song.ChannelsBass, song.ChannelsBassStart);//channel);
            }
            //channel = channel + song.ChannelsBass;
            if (song.ChannelsGuitar > 0 && (stems.Contains("guitar") || stems.Contains("allstems")))
            {
                matrix = DoMatrixPanning(song, matrix, ArrangedChannels, song.ChannelsGuitar, song.ChannelsGuitarStart);//channel);
            }
            //channel = channel + song.ChannelsGuitar;
            if (song.ChannelsVocals > 0 && (stems.Contains("vocals") || stems.Contains("allstems")))
            {
                matrix = DoMatrixPanning(song, matrix, ArrangedChannels, song.ChannelsVocals, song.ChannelsVocalsStart);//channel);
            }
            //channel = channel + song.ChannelsVocals;
            if (song.ChannelsKeys > 0 && (stems.Contains("keys") || stems.Contains("allstems")))
            {
                matrix = DoMatrixPanning(song, matrix, ArrangedChannels, song.ChannelsKeys, song.ChannelsKeysStart);//channel);
            }
            //channel = channel + song.ChannelsKeys;
            if (song.ChannelsCrowd > 0 && !stems.Contains("NOcrowd") && (stems.Contains("crowd") || stems.Contains("allstems")))
            {
                matrix = DoMatrixPanning(song, matrix, ArrangedChannels, song.ChannelsCrowd, song.ChannelsCrowdStart);//channel);
            }
            //channel = channel + song.ChannelsCrowd;
            if ((stems.Contains("backing") || stems.Contains("allstems"))) //song.ChannelsBacking > 0 &&  ---- should always be enabled per specifications
            {
                int total = chans;
                var backing = total - song.ChannelsBass - song.ChannelsDrums - song.ChannelsGuitar - song.ChannelsKeys - song.ChannelsVocals - song.ChannelsCrowd;
                if (backing > 0) //backing not required 
                {
                    if (song.ChannelsCrowdStart + song.ChannelsCrowd == total) //crowd channels are last
                    {
                        matrix = DoMatrixPanning(song, matrix, ArrangedChannels, backing, song.ChannelsCrowdStart - backing);//channel);                        
                    }
                    else
                    {
                        matrix = DoMatrixPanning(song, matrix, ArrangedChannels, backing, total - backing);//channel);
                    }
                }
            }
            return matrix;
        }

        public int[] ArrangeStreamChannels(int totalChannels, bool isOgg)
        {
            var channels = new int[totalChannels];
            if (isOgg)
            {
                switch (totalChannels)
                {
                    case 3:
                        channels[0] = 0;
                        channels[1] = 2;
                        channels[2] = 1;
                        break;
                    case 5:
                        channels[0] = 0;
                        channels[1] = 2;
                        channels[2] = 1;
                        channels[3] = 3;
                        channels[4] = 4;
                        break;
                    case 6:
                        channels[0] = 0;
                        channels[1] = 2;
                        channels[2] = 1;
                        channels[3] = 4;
                        channels[4] = 5;
                        channels[5] = 3;
                        break;
                    case 7:
                        channels[0] = 0;
                        channels[1] = 2;
                        channels[2] = 1;
                        channels[3] = 5;
                        channels[4] = 6;
                        channels[5] = 4;
                        channels[6] = 3;
                        break;
                    case 8:
                        channels[0] = 0;
                        channels[1] = 2;
                        channels[2] = 1;
                        channels[3] = 6;
                        channels[4] = 4;
                        channels[5] = 7;
                        channels[6] = 5;
                        channels[7] = 3;
                        break;
                    default:
                        goto DoAllChannels;
                }
                return channels;
            }
        DoAllChannels:
            for (var i = 0; i < totalChannels; i++)
            {
                channels[i] = i;
            }
            return channels;
        }

        private static float[,] DoMatrixPanning(SongData song, float[,] in_matrix, IList<int> ArrangedChannels, int inst_channels, int curr_channel)
        {
            if (inst_channels <= 0 || curr_channel < 0 || curr_channel >= ArrangedChannels.Count) return in_matrix;
            inst_channels = Math.Min(inst_channels, ArrangedChannels.Count - curr_channel);
            if (inst_channels > 2)
            {
                // Preserve each channel of a multi-channel stem, including unusual backing stems.
                for (int i = 0; i < inst_channels; i++)
                    DoMatrixPanning(song, in_matrix, ArrangedChannels, 1, curr_channel + i);
                return in_matrix;
            }
            //by default matrix values will be 0 = 0 volume
            //if nothing is assigned here, it stays at 0 so that channel won't be played
            //otherwise we assign a volume level based on the dta volumes

            //initialize output matrix based on input matrix, just in case something fails there's something going out
            var matrix = in_matrix;

            //split attenuation and panning info from DTA file for index access
            var volumes = (song.AttenuationValues ?? "").Split(new char[0], StringSplitOptions.RemoveEmptyEntries);
            var pans = (song.PanningValues ?? "").Split(new char[0], StringSplitOptions.RemoveEmptyEntries);

            //BASS.NET lets us specify maximum volume when converting dB to Level
            //in case we want to change this letter, it's only one value to change
            const double max_dB = 1.0;

            //technically we could do each channel, but Magma only allows us to specify volume per track, 
            //so both channels should have same volume, let's same a tiny bit of processing power
            float vol;
            try
            {
                vol = (float)Utils.DBToLevel(double.Parse(volumes[ArrangedChannels[curr_channel]], CultureInfo.InvariantCulture), max_dB);
            }
            catch (Exception)
            {
                vol = (float)1.0;
            }

            //assign volume level to channels in the matrix
            if (inst_channels == 2) //is it a stereo track
            {
                try
                {
                    //assign current channel (left) to left channel
                    matrix[0, ArrangedChannels[curr_channel]] = vol;
                }
                catch (Exception)
                { }
                try
                {
                    //assign next channel (right) to the right channel
                    matrix[1, ArrangedChannels[curr_channel + 1]] = vol;
                }
                catch (Exception)
                { }
            }
            else
            {
                //it's a mono track, let's assign based on the panning vaue
                double pan;
                try
                {
                    pan = double.Parse(pans[ArrangedChannels[curr_channel]], CultureInfo.InvariantCulture);
                }
                catch (Exception)
                {
                    pan = 0.0; // in case there's an error above, it gets centered
                }

                if (pan <= 0) //centered or left, assign it to the left channel
                {
                    matrix[0, ArrangedChannels[curr_channel]] = vol;
                }
                if (pan >= 0) //centered or right, assignt to the right channel
                {
                    matrix[1, ArrangedChannels[curr_channel]] = vol;
                }
            }
            return matrix;
        }

        /// <summary>
        /// Simple function to safely delete files
        /// </summary>
        /// <param name="file">Full path of file to be deleted</param>
        public void DeleteFile(string file)
        {
            if (string.IsNullOrEmpty(file) || !File.Exists(file)) return;
            try
            {
                File.Delete(file);
            }
            catch (Exception)
            { }
        }

        /// <summary>
        /// Returns string with correctly formatted characters
        /// </summary>
        /// <param name="raw_line">Raw line from songs.dta file</param>
        /// <returns></returns>
        public string FixBadChars(string raw_line)
        {
            var line = raw_line.Replace("Ã¡", "á");
            line = line.Replace("Ã©", "é");
            line = line.Replace("Ã¨", "è");
            line = line.Replace("ÃŠ", "Ê");
            line = line.Replace("Ã¬", "ì");
            line = line.Replace("Ã­­­", "í");
            line = line.Replace("Ã¯", "ï");
            line = line.Replace("Ã–", "Ö");
            line = line.Replace("Ã¶", "ö");
            line = line.Replace("Ã³", "ó");
            line = line.Replace("Ã²", "ò");
            line = line.Replace("Ãœ", "Ü");
            line = line.Replace("Ã¼", "ü");
            line = line.Replace("Ã¹", "ù");
            line = line.Replace("Ãº", "ú");
            line = line.Replace("Ã¿", "ÿ");
            line = line.Replace("Ã±", "ñ");
            line = line.Replace("ï¿½", "");
            line = line.Replace("�", "");
            line = line.Replace("E½", "");
            return line;
        }

        public Image NemoLoadImage(string file)
        {
            if (!File.Exists(file))
            {
                return null;
            }
            Image img;
            using (var bmpTemp = new Bitmap(file))
            {
                img = new Bitmap(bmpTemp);
            }
            return img;
        }

        public MidiFile NemoLoadMIDI(string midi_in)
        {
            try
            {
                return new MidiFile(midi_in, false);
            }
            catch (Exception firstError)
            {
                // First normalize running status and malformed SMPTE meta events in managed code.
                if (MidiCompatibility.TryNormalize(midi_in, out byte[] repaired))
                {
                    var repairedPath = Path.Combine(Path.GetTempPath(), "RokDrummer-midi-" + Guid.NewGuid().ToString("N") + ".mid");
                    try
                    {
                        File.WriteAllBytes(repairedPath, repaired);
                        return new MidiFile(repairedPath, false);
                    }
                    catch (Exception retryError) { Debug.WriteLine(retryError); }
                    finally { DeleteFile(repairedPath); }
                }
                // Other malformed MIDI files still use the legacy fallback.
                var midishrink = Path.Combine(Application.StartupPath, "bin", "midishrink.exe");
                if (!File.Exists(midishrink))
                    throw new InvalidDataException("MIDI parsing failed and midishrink.exe is unavailable.", firstError);

                var midi_out = Path.Combine(Path.GetTempPath(), "RokDrummer-midi-" + Guid.NewGuid().ToString("N") + ".mid");
                try
                {
                    var startInfo = new ProcessStartInfo
                    {
                        CreateNoWindow = true,
                        UseShellExecute = false,
                        FileName = midishrink,
                        Arguments = "\"" + midi_in + "\" \"" + midi_out + "\"",
                        WorkingDirectory = Path.GetDirectoryName(midi_in) ?? Environment.CurrentDirectory
                    };
                    using (var process = Process.Start(startInfo))
                    {
                        if (process == null) throw new IOException("Unable to start midishrink.");
                        if (!process.WaitForExit(15000))
                        {
                            try { process.Kill(); process.WaitForExit(); } catch { }
                            throw new TimeoutException("MIDI repair timed out.");
                        }
                        if (process.ExitCode != 0 || !File.Exists(midi_out))
                            throw new InvalidDataException("midishrink could not repair that MIDI.", firstError);
                    }
                    return new MidiFile(midi_out, false);
                }
                catch (Exception repairError)
                {
                    throw new InvalidDataException(firstError.Message + " (MIDI repair failed: " + repairError.Message + ")", firstError);
                }
                finally
                {
                    DeleteFile(midi_out);
                }
            }
        }

        /// <summary>
        /// Use to quickly grab value on right side of = in C3 options/fix files
        /// </summary>
        /// <param name="raw_line">Raw line from the c3 file</param>
        /// <returns></returns>
        public string GetConfigString(string raw_line)
        {
            var line = raw_line;
            var index = line.IndexOf("=", StringComparison.Ordinal) + 1;
            try
            {
                line = line.Substring(index, line.Length - index);
            }
            catch (Exception)
            {
                line = "";
            }
            return line.Trim();
        }

        /// <summary>
        /// Loads and formats help file for display on the HelpForm
        /// </summary>
        /// <param name="file">Name of the file, path assumed to be \bin\help/</param>
        /// <returns></returns>
        public string ReadHelpFile(string file)
        {
            var message = "";
            var helpfile = Application.StartupPath + "\\bin\\help\\" + file;
            if (File.Exists(helpfile))
            {
                var sr = new StreamReader(helpfile);
                while (sr.Peek() > 0)
                {
                    var line = sr.ReadLine();
                    message = message == "" ? line : message + "\r\n" + line;
                }
                sr.Dispose();
            }
            else
            {
                message = "Could not find help file, please redownload this program and DO NOT delete any files";
            }

            return message;
        }
    }
}


