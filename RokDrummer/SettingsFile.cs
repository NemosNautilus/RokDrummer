using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;

namespace RokDrummer
{
    // The original text format is retained, but no setting depends on its line number.
    internal sealed class SettingsFile
    {
        private readonly Dictionary<string, string> values =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static SettingsFile Read(string path)
        {
            var settings = new SettingsFile();
            if (!File.Exists(path)) return settings;
            try
            {
                foreach (var raw in File.ReadLines(path))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("//") || line.StartsWith("#") || line.StartsWith(";"))
                        continue;
                    int separator = line.IndexOf('=');
                    if (separator <= 0) continue;
                    string key = line.Substring(0, separator).Trim();
                    if (key.Length != 0) settings.values[key] = line.Substring(separator + 1).Trim();
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Settings read failed: " + path + " - " + ex.Message);
            }
            return settings;
        }

        public string Text(string key, string fallback = "")
            => values.TryGetValue(key, out string value) ? value : fallback;

        public bool Boolean(string key, bool fallback)
            => bool.TryParse(Text(key), out bool value) ? value : fallback;

        public int Integer(string key, int fallback, int min, int max)
            => int.TryParse(Text(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                && value >= min && value <= max ? value : fallback;

        public double Volume(string key, double fallback)
        {
            var text = Text(key);
            // Accept both invariant values and old configurations written with a decimal comma.
            if ((!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) &&
                 !double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out number) &&
                 !double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out number))
                 || double.IsNaN(number) || double.IsInfinity(number))
                return fallback;
            return Math.Max(0, Math.Min(1, number));
        }

        public T EnumValue<T>(string key, T fallback) where T : struct
            => Enum.TryParse(Text(key), true, out T value) ? value : fallback;

        public Point Location(string key, Point fallback)
        {
            var parts = Text(key).Split(',');
            if (parts.Length == 2 &&
                int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int x) &&
                int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int y))
                return new Point(x, y);
            return fallback;
        }

        public static void Write(string path, string header, IEnumerable<KeyValuePair<string, object>> entries)
        {
            // Write beside the existing file, then replace it atomically. A failed write
            // leaves the existing configuration in place rather than truncating it.
            string directory = Path.GetDirectoryName(Path.GetFullPath(path));
            Directory.CreateDirectory(directory);
            string temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var writer = new StreamWriter(temporary, false, new UTF8Encoding(false)))
                {
                    writer.WriteLine(header);
                    foreach (var entry in entries)
                    {
                        string value = Convert.ToString(entry.Value, CultureInfo.InvariantCulture) ?? "";
                        writer.WriteLine(entry.Key + "=" + value);
                    }
                }
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary))
                    try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }
}
