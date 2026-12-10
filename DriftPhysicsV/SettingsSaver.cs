using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace DriftPhysics
{
    /// <summary>
    /// Writes settings that the player changes in the game to the INI: only their own lines, in the file as it is then.
    /// What the mod changes by itself, and test settings, must not be set here. Uses no game calls.
    /// </summary>
    sealed class SettingsSaver
    {
        struct Change
        {
            public string Section, Name, Value;
        }

        /// <summary>Time without another change before writing, and before trying again when that fails, s; and how often.</summary>
        const double Delay = 1.0, RetryDelay = 3.0;
        const int MaxTries = 4;

        readonly string path;
        readonly List<Change> changes = new List<Change>();
        readonly Stopwatch clock = Stopwatch.StartNew();
        double due;
        int tries;

        /// <summary>Off leaves the file alone.</summary>
        public bool On = true;
        /// <summary>Why the last changes could not be saved, or null; the script shows it and clears it.</summary>
        public string Error;

        public SettingsSaver(string path)
        {
            this.path = path;
        }

        public void Set(string section, string name, bool value) => Set(section, name, value ? "true" : "false");

        public void Set(string section, string name, string value)
        {
            if (!On)
            {
                return;
            }
            changes.RemoveAll(c => c.Section == section && c.Name == name);
            changes.Add(new Change { Section = section, Name = name, Value = value });
            due = clock.Elapsed.TotalSeconds + Delay;
            tries = 0;
        }

        /// <summary>Call every frame.</summary>
        public void Update()
        {
            if (changes.Count > 0 && clock.Elapsed.TotalSeconds >= due)
            {
                Write();
            }
        }

        /// <summary>Writes what is waiting now: before the settings are read again, or the script stops.</summary>
        public void Flush()
        {
            if (changes.Count > 0)
            {
                tries = MaxTries;
                Write();
            }
        }

        void Write()
        {
            try
            {
                byte[] old = File.Exists(path) ? ReadAll(path) : Array.Empty<byte>();
                string text = Decode(old, out Encoding encoding, out int start), changed = text;
                foreach (Change c in changes)
                {
                    changed = Replace(changed, c.Section, c.Name, c.Value);
                }
                if (changed != text)
                {
                    // The whole file beside it, then in its place, so it is never half written.
                    string temp = path + ".tmp";
                    using (var f = new FileStream(temp, FileMode.Create, FileAccess.Write))
                    {
                        byte[] bytes = encoding.GetBytes(changed);
                        f.Write(old, 0, start);
                        f.Write(bytes, 0, bytes.Length);
                    }
                    if (File.Exists(path))
                    {
                        File.Replace(temp, path, null);
                    }
                    else
                    {
                        File.Move(temp, path);
                    }
                }
                changes.Clear();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                // Another program can have it open for a moment.
                due = clock.Elapsed.TotalSeconds + RetryDelay;
                if (++tries >= MaxTries)
                {
                    changes.Clear();
                    Error = e.Message;
                    TryDelete(path + ".tmp");
                }
            }
        }

        static void TryDelete(string file)
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
            }
        }

        static byte[] ReadAll(string file)
        {
            using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var m = new MemoryStream())
            {
                f.CopyTo(m);
                return m.ToArray();
            }
        }

        /// <summary>The file's text after its byte order mark, which is start bytes long, and the encoding that gives the same bytes again.</summary>
        static string Decode(byte[] b, out Encoding encoding, out int start)
        {
            start = 0;
            if (b.Length >= 2 && ((b[0] == 0xFF && b[1] == 0xFE) || (b[0] == 0xFE && b[1] == 0xFF)))
            {
                encoding = b[0] == 0xFF ? Encoding.Unicode : Encoding.BigEndianUnicode;
                start = 2;
                return encoding.GetString(b, 2, b.Length - 2);
            }
            if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF)
            {
                start = 3;
            }
            try
            {
                encoding = new UTF8Encoding(false, true);
                return encoding.GetString(b, start, b.Length - start);
            }
            catch (DecoderFallbackException)
            {
                // Saved in a Windows code page: each byte as one character, and back.
                start = 0;
                encoding = Encoding.GetEncoding(28591);
                return encoding.GetString(b);
            }
        }

        /// <summary>
        /// Text with the value of name in section replaced, in the first line that has it, as ScriptSettings reads it; or with a
        /// new line at the end of the section, or a new section.
        /// </summary>
        public static string Replace(string text, string section, string name, string value)
        {
            string newLine = text.Contains("\r\n") || text.Length == 0 ? "\r\n" : "\n", current = "";
            // After the section's last line that isn't empty or a comment, where a new one goes.
            int insert = -1;
            for (int at = 0; at < text.Length;)
            {
                int end = text.IndexOf('\n', at), next = end < 0 ? text.Length : end + 1;
                string line = text.Substring(at, next - at), bare = line.Trim();
                if (bare.StartsWith("[", StringComparison.Ordinal) && bare.Contains("]"))
                {
                    current = bare.Substring(1, bare.IndexOf(']') - 1).Trim();
                    if (insert < 0 && Same(current, section))
                    {
                        insert = next;
                    }
                }
                else if (Same(current, section) && bare.Length > 0 && !bare.StartsWith(";", StringComparison.Ordinal) && !bare.StartsWith("//", StringComparison.Ordinal) && line.Contains("="))
                {
                    int equals = line.IndexOf('=');
                    if (Same(line.Substring(0, equals).Trim(), name))
                    {
                        // Spaces around the value, a comment after it, and the line's end stay.
                        string rest = line.Substring(equals + 1), body = rest.TrimEnd('\r', '\n');
                        int comment = body.IndexOf("//", StringComparison.Ordinal);
                        string old = comment < 0 ? body : body.Substring(0, comment), trimmed = old.Trim();
                        int lead = trimmed.Length == 0 ? 0 : old.IndexOf(trimmed, StringComparison.Ordinal);
                        string before = trimmed.Length == 0 ? " " : old.Substring(0, lead), after = trimmed.Length == 0 ? (comment < 0 ? "" : " ") : old.Substring(lead + trimmed.Length);
                        return text.Substring(0, at + equals + 1) + before + value + after + (comment < 0 ? "" : body.Substring(comment))
                            + rest.Substring(body.Length) + text.Substring(next);
                    }
                    insert = next;
                }
                at = next;
            }
            string added = name + " = " + value + newLine;
            if (insert >= 0)
            {
                string head = text.Substring(0, insert);
                return head + (head.EndsWith("\n", StringComparison.Ordinal) ? "" : newLine) + added + text.Substring(insert);
            }
            string gap = text.Length == 0 ? "" : text.EndsWith("\n", StringComparison.Ordinal) ? newLine : newLine + newLine;
            return text + gap + "[" + section + "]" + newLine + added;
        }

        static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
    }
}
