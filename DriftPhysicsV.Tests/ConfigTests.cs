using System;
using System.IO;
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
