using System;
using System.IO;
using System.Windows.Forms;
using Xunit;
using Control = GTA.Control;

namespace DriftPhysics.Tests
{
    public class ConfigTests
    {
        [Theory]
        [InlineData("ScriptRT+ScriptRDwon")]
        [InlineData("ScriptRT+")]
        [InlineData("ScriptRT, ScriptRDown")]
        [InlineData("ScriptRT+99999")]
        public void UnreadableButtonGivesTheDefaultCombination(string text)
        {
            WithConfig("[Keys]\nNitroPad = " + text + "\nMenuPad = " + text + "\n", c =>
            {
                Assert.Equal(new[] { Control.ScriptRT, Control.ScriptRDown }, c.NitroPad);
                Assert.Empty(c.MenuPad);
            });
        }

        [Fact]
        public void ReadsButtonsInOrderInAnyCase()
        {
            WithConfig("[Keys]\nMenuPad = scriptrb + ScriptPadDown\nNitroPad =\n", c =>
            {
                Assert.Equal(new[] { Control.ScriptRB, Control.ScriptPadDown }, c.MenuPad);
                Assert.Empty(c.NitroPad);
            });
        }

        [Theory]
        [InlineData("F11", Keys.F11)]
        [InlineData("ctrl + f11", Keys.Control | Keys.F11)]
        [InlineData("Alt+Shift+K", Keys.Alt | Keys.Shift | Keys.K)]
        [InlineData("OemOpenBrackets", Keys.OemOpenBrackets)]
        public void ReadsKeysWithModifiers(string text, Keys expected)
        {
            Assert.True(Config.TryParseKey(text, out Keys key));
            Assert.Equal(expected, key);
            Assert.True(Config.TryParseKey(Config.KeyName(key), out Keys again));
            Assert.Equal(key, again);
        }

        [Theory]
        [InlineData("")]
        [InlineData("Ctrl")]
        [InlineData("Ctrl+")]
        [InlineData("F99")]
        public void RejectsTextWithoutAKey(string text)
        {
            Assert.False(Config.TryParseKey(text, out _));
        }

        [Fact]
        public void NoneUnbindsAKeyAndUnreadableGivesTheDefault()
        {
            Keys menu = Keys.None, log = Keys.None;
            WithConfig("", c => (menu, log) = (c.MenuKey, c.LogKey));
            WithConfig("[Keys]\nMenu = none\nLog = F99\n", c =>
            {
                Assert.Equal(Keys.None, c.MenuKey);
                Assert.Equal(log, c.LogKey);
            });
            Assert.NotEqual(Keys.None, menu);
        }

        [Fact]
        public void ListsHandlingSectionsInOrder()
        {
            WithConfig("[Handling.FD]\nPolicy = profile\n; [Handling.COMMENT]\n  [Handling.er34 ]\n[HandlingLayer]\n",
                c => Assert.Equal(new[] { "FD", "er34" }, c.HandlingSections));
        }

        [Fact]
        public void LimitsShares()
        {
            WithConfig("[Telemetry]\nGaugeRevBeepVolume = 3\nGaugeRevBeepSustain = -1\nGaugeSwayAmount = -2\n", c =>
            {
                Assert.Equal(1f, c.GaugeRevBeepVolume);
                Assert.Equal(0f, c.GaugeRevBeepSustain);
                Assert.Equal(0f, c.GaugeSwayAmount);
            });
        }

        static void WithConfig(string text, Action<Config> test)
        {
            using (var dir = new TempDir())
            {
                string path = dir.File("DriftPhysicsV.ini");
                File.WriteAllText(path, text);
                test(Config.Load(path));
            }
        }
    }
}
