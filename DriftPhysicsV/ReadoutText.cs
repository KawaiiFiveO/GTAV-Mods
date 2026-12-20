// Test readouts at the top of the screen, as short lines.

using System.Collections.Generic;
using System.Drawing;
using GTA.UI;

namespace DriftPhysics
{
    /// <summary>
    /// A readout drawn as one text element per line, each wrapped at spaces to fit one of the script hook's substrings,
    /// so no ~ code is split between two.
    /// </summary>
    sealed class ReadoutText
    {
        /// <summary>Most characters on a line, under the script hook's 99 to a substring.</summary>
        public const int MaxLine = 95;
        const float LineHeight = 16f;

        readonly PointF position;
        readonly List<TextElement> lines = new List<TextElement>();

        public ReadoutText(PointF position)
        {
            this.position = position;
        }

        /// <summary>Draws text for this frame, its lines split at ~n~ and wrapped by Wrap.</summary>
        public void Draw(string text)
        {
            List<string> wrapped = Wrap(text, MaxLine);
            for (int i = 0; i < wrapped.Count; i++)
            {
                if (i == lines.Count)
                {
                    lines.Add(new TextElement("", PointF.Empty, 0.32f, Color.White, GTA.UI.Font.ChaletLondon) { Shadow = true, Outline = true });
                }
                lines[i].Position = new PointF(position.X, position.Y + i * LineHeight);
                lines[i].Caption = wrapped[i];
                lines[i].Draw();
            }
        }

        /// <summary>Text's lines, split at ~n~ and wrapped at spaces to at most max characters; a longer word is cut.</summary>
        public static List<string> Wrap(string text, int max)
        {
            var result = new List<string>();
            foreach (string line in (text ?? "").Split(new[] { "~n~" }, System.StringSplitOptions.None))
            {
                string rest = line;
                while (rest.Length > max)
                {
                    int cut = rest.LastIndexOf(' ', max);
                    if (cut <= 0)
                    {
                        cut = max;
                    }
                    result.Add(rest.Substring(0, cut).TrimEnd());
                    rest = rest.Substring(cut).TrimStart();
                }
                result.Add(rest);
            }
            return result;
        }
    }
}
