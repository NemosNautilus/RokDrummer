using System;
using System.Collections.Generic;
using System.IO;
using Un4seen.Bass;

namespace RokDrummer
{
    // BASS owns the sample data and the bounded pool of playback channels.
    internal sealed class DrumSampleBank : IDisposable
    {
        private const int VoicesPerPad = 8;
        private readonly int[] samples;
        private readonly Dictionary<int, float>[] velocities;
        private readonly int[] channels = new int[VoicesPerPad];
        private float masterVolume = 1f;

        public DrumSampleBank(int padCount)
        {
            samples = new int[padCount];
            velocities = new Dictionary<int, float>[padCount];
            for (int i = 0; i < padCount; i++)
                velocities[i] = new Dictionary<int, float>(VoicesPerPad);
        }

        public string ReplacePad(int pad, string path)
        {
            FreePad(pad);
            if (!File.Exists(path)) return Path.GetFileName(path) + ": missing";
            samples[pad] = Bass.BASS_SampleLoad(path, 0L, 0, VoicesPerPad,
                BASSFlag.BASS_SAMPLE_FLOAT | BASSFlag.BASS_SAMPLE_OVER_POS);
            return samples[pad] == 0 ? Path.GetFileName(path) + ": " + Bass.BASS_ErrorGetCode() : null;
        }

        private void FreePad(int pad)
        {
            if (samples[pad] != 0)
            {
                Bass.BASS_SampleFree(samples[pad]);
                samples[pad] = 0;
            }
            velocities[pad].Clear();
        }

        public static float VelocityGain(bool useVelocity, int velocity)
        {
            return useVelocity ? Math.Max(0, Math.Min(127, velocity)) / 127f : 1f;
        }

        public void Play(int pad, bool useVelocity, int velocity)
        {
            if (samples[pad] == 0) return;
            int voice = Bass.BASS_SampleGetChannel(samples[pad], BASSFlag.BASS_DEFAULT);
            if (voice == 0) throw new InvalidOperationException("Getting drum voice: " + Bass.BASS_ErrorGetCode());
            float gain = VelocityGain(useVelocity, velocity);
            // Channel handles may change as the pool is recycled. Retain only live handles.
            var gains = velocities[pad];
            if (gains.Count >= VoicesPerPad && !gains.ContainsKey(voice))
            {
                int count = Bass.BASS_SampleGetChannels(samples[pad], channels);
                if (count >= 0)
                {
                    var current = new Dictionary<int, float>(VoicesPerPad);
                    for (int i = 0; i < count; i++)
                        if (gains.TryGetValue(channels[i], out float previous))
                            current[channels[i]] = previous;
                    velocities[pad] = gains = current;
                }
                else gains.Clear();
            }
            gains[voice] = gain;
            if (!Bass.BASS_ChannelSetAttribute(voice, BASSAttribute.BASS_ATTRIB_VOL, masterVolume * gain)
                || !Bass.BASS_ChannelPlay(voice, true))
                throw new InvalidOperationException("Playing drum voice: " + Bass.BASS_ErrorGetCode());
        }

        public void SetMasterVolume(double volume)
        {
            masterVolume = (float)Math.Max(0, Math.Min(1, volume));
            for (int pad = 0; pad < samples.Length; pad++)
            {
                if (samples[pad] == 0) continue;
                int count = Bass.BASS_SampleGetChannels(samples[pad], channels);
                for (int i = 0; i < count; i++)
                    if (velocities[pad].TryGetValue(channels[i], out float gain))
                        Bass.BASS_ChannelSetAttribute(channels[i], BASSAttribute.BASS_ATTRIB_VOL, masterVolume * gain);
            }
        }

        public void Dispose()
        {
            for (int i = 0; i < samples.Length; i++) FreePad(i);
        }
    }
}
