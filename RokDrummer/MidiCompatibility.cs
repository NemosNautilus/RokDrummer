using System;
using System.IO;

namespace RokDrummer
{
    internal static class MidiCompatibility
    {
        // Normalize running status and malformed SMPTE offsets on a temporary
        // copy. Some older NAudio builds misinterpret otherwise valid running
        // status after meta events. Explicit status bytes avoid that ambiguity.
        public static bool TryNormalize(string path, out byte[] result)
        {
            result = null;
            byte[] data = File.ReadAllBytes(path);
            try
            {
                int position = 0;
                if (ReadInt(data, ref position) != 0x4D546864) return false;
                int headerLength = ReadInt(data, ref position);
                if (headerLength < 6 || headerLength > data.Length - position) return false;
                position += headerLength;
                bool changed = false;
                using (var output = new MemoryStream())
                {
                    output.Write(data, 0, position);
                    while (position < data.Length)
                    {
                        int chunkStart = position;
                        int type = ReadInt(data, ref position);
                        int length = ReadInt(data, ref position);
                        if (length < 0 || length > data.Length - position) return false;
                        int end = position + length;
                        if (type != 0x4D54726B)
                        {
                            output.Write(data, chunkStart, end - chunkStart);
                            position = end;
                            continue;
                        }
                        int runningStatus = 0;
                        using (var track = new MemoryStream())
                        {
                            while (position < end)
                            {
                                int deltaStart = position;
                                ReadVariable(data, ref position, end);
                                track.Write(data, deltaStart, position - deltaStart);
                                if (position >= end) return false;
                                int status = data[position];
                                if (status >= 0x80)
                                {
                                    position++;
                                    if (status < 0xF0) runningStatus = status;
                                }
                                else
                                {
                                    if (runningStatus == 0) return false;
                                    status = runningStatus;
                                    changed = true;
                                }
                                track.WriteByte((byte)status);
                                if (status == 0xFF)
                                {
                                    if (position >= end) return false;
                                    int meta = data[position++];
                                    int lengthStart = position;
                                    int size = ReadVariable(data, ref position, end);
                                    if (size > end - position) return false;
                                    if (meta == 0x54 && size != 5)
                                    {
                                        meta = 0x01;
                                        changed = true;
                                    }
                                    track.WriteByte((byte)meta);
                                    track.Write(data, lengthStart, position + size - lengthStart);
                                    position += size;
                                }
                                else if (status == 0xF0 || status == 0xF7)
                                {
                                    int lengthStart = position;
                                    int size = ReadVariable(data, ref position, end);
                                    if (size > end - position) return false;
                                    track.Write(data, lengthStart, position + size - lengthStart);
                                    position += size;
                                }
                                else if (status >= 0x80 && status <= 0xEF)
                                {
                                    int kind = status & 0xF0;
                                    int size = kind == 0xC0 || kind == 0xD0 ? 1 : 2;
                                    if (size > end - position) return false;
                                    track.Write(data, position, size);
                                    position += size;
                                }
                                else return false;
                            }
                            WriteInt(output, type);
                            WriteInt(output, checked((int)track.Length));
                            track.Position = 0;
                            track.CopyTo(output);
                        }
                    }
                    if (!changed) return false;
                    result = output.ToArray();
                    return true;
                }
            }
            catch (InvalidDataException) { return false; }
        }

        private static int ReadInt(byte[] data, ref int p)
        {
            if (p > data.Length - 4) throw new InvalidDataException("Truncated MIDI chunk.");
            int value = (data[p] << 24) | (data[p + 1] << 16) | (data[p + 2] << 8) | data[p + 3];
            p += 4;
            return value;
        }

        private static void WriteInt(Stream stream, int value)
        {
            stream.WriteByte((byte)(value >> 24));
            stream.WriteByte((byte)(value >> 16));
            stream.WriteByte((byte)(value >> 8));
            stream.WriteByte((byte)value);
        }

        private static int ReadVariable(byte[] data, ref int p, int end)
        {
            int value = 0;
            for (int i = 0; i < 4 && p < end; i++)
            {
                byte b = data[p++];
                value = (value << 7) | (b & 0x7F);
                if ((b & 0x80) == 0) return value;
            }
            throw new InvalidDataException("Invalid MIDI variable-length value.");
        }
    }
}
