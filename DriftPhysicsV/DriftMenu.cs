using System;
using System.Collections.Generic;
using System.Linq;
using LemonUI;
using LemonUI.Menus;

namespace DriftPhysics
{
    /// <summary>
    /// The in-game menu: module toggles, choices, actions, and submenus, drawn with LemonUI. Items read their state from the
    /// script each frame the menu is open.
    /// </summary>
    sealed class DriftMenu
    {
        const string Arrows = ">>";

        readonly ObjectPool pool;
        readonly NativeMenu menu;
        readonly List<DriftMenu> submenus = new List<DriftMenu>();
        /// <summary>For each item, what brings it in step with the script.</summary>
        readonly List<Action> syncs = new List<Action>();
        bool syncing;
        /// <summary>For a submenu built each time it opens: what builds it, and whether to build it again now.</summary>
        Action<DriftMenu> builder;
        bool rebuild;
        /// <summary>A submenu of this one opened, so the next build keeps the selected line on the way back.</summary>
        bool childShown;
        /// <summary>The selected line's row on the screen, from the top of the lines shown.</summary>
        int selectedRow;

        /// <summary>The subtitle shows in capitals, after prefix as it is.</summary>
        public DriftMenu(string subtitle, string prefix = "") : this(prefix + subtitle.ToUpperInvariant(), new ObjectPool())
        {
        }

        DriftMenu(string name, ObjectPool pool)
        {
            this.pool = pool;
            menu = new NativeMenu("DriftPhysicsV", name) { KeepNameCasing = true };
            menu.SelectedIndexChanged += (sender, e) => selectedRow = e.OnScreen;
            pool.Add(menu);
        }

        /// <summary>True while this menu or one of its submenus is open; setting it opens this one, or closes them all.</summary>
        public bool Visible
        {
            get => menu.Visible || submenus.Any(m => m.Visible);
            set
            {
                foreach (DriftMenu m in submenus)
                {
                    m.Visible = false;
                }
                if (value)
                {
                    Sync();
                }
                menu.Visible = value;
            }
        }

        /// <summary>An item that opens a submenu, which the Back key leaves; with on, it also shows On or Off.</summary>
        public DriftMenu AddMenu(string title, string description, Func<bool> on = null)
        {
            var sub = new DriftMenu(title.ToUpperInvariant(), pool);
            NativeSubmenuItem item = menu.AddSubMenu(sub.menu, Arrows);
            item.Title = title;
            item.Description = description;
            // The submenu's items are in step in its first frame too.
            sub.menu.Shown += (sender, e) =>
            {
                childShown = true;
                sub.Sync();
            };
            submenus.Add(sub);
            if (on != null)
            {
                syncs.Add(() =>
                {
                    string text = (on() ? "On " : "Off ") + Arrows;
                    if (item.AltTitle != text)
                    {
                        item.AltTitle = text;
                    }
                });
            }
            return sub;
        }

        /// <summary>An item that opens a submenu, which the Back key leaves, with alt() before its arrows.</summary>
        public DriftMenu AddMenu(string title, string description, Func<string> alt)
        {
            DriftMenu sub = AddMenu(title, description);
            NativeSubmenuItem item = (NativeSubmenuItem)menu.Items[menu.Items.Count - 1];
            syncs.Add(() =>
            {
                string a = alt();
                string text = a.Length > 0 ? a + " " + Arrows : Arrows;
                if (item.AltTitle != text)
                {
                    item.AltTitle = text;
                }
            });
            return sub;
        }

        /// <summary>
        /// An item that opens a submenu whose items build adds each time it opens, and after Rebuild.
        /// </summary>
        public void AddBuiltMenu(string title, string description, Action<DriftMenu> build, Func<string> alt = null)
        {
            var sub = new DriftMenu(title.ToUpperInvariant(), pool) { builder = build };
            NativeSubmenuItem item = menu.AddSubMenu(sub.menu, Arrows);
            item.Title = title;
            item.Description = description;
            sub.menu.Shown += (sender, e) =>
            {
                sub.Build(sub.childShown);
                sub.childShown = false;
            };
            submenus.Add(sub);
            if (alt != null)
            {
                syncs.Add(() =>
                {
                    string text = alt() + " " + Arrows;
                    if (item.AltTitle != text)
                    {
                        item.AltTitle = text;
                    }
                });
            }
        }

        /// <summary>Builds this submenu again in the next frame, for items that came or went, keeping the selected line.</summary>
        public void Rebuild() => rebuild = true;

        void Build(bool keepSelection)
        {
            int selected = menu.SelectedIndex, firstShown = selected - selectedRow;
            rebuild = false;
            menu.Clear();
            syncs.Clear();
            foreach (DriftMenu sub in submenus)
            {
                sub.Discard();
            }
            submenus.Clear();
            builder(this);
            if (keepSelection && menu.Items.Count > 0)
            {
                Select(Math.Max(0, Math.Min(selected, menu.Items.Count - 1)), firstShown);
            }
            Sync();
        }

        /// <summary>
        /// Selects a line with the lines shown starting at first, as near as the list allows. Clear scrolls the list to its
        /// top, and LemonUI scrolls only as far as a selection needs: selecting the last line to show first, then the line,
        /// scrolls to first.
        /// </summary>
        void Select(int index, int first)
        {
            int count = menu.Items.Count, shown = menu.MaxItems;
            first = Math.Max(0, Math.Min(Math.Min(first, index), count - shown));
            first = Math.Max(first, index - shown + 1);
            Sound sound = menu.SoundUpDown;
            menu.SoundUpDown = null;
            menu.SelectedIndex = Math.Min(count - 1, first + shown - 1);
            menu.SelectedIndex = index;
            menu.SoundUpDown = sound;
        }

        /// <summary>Takes this menu and its submenus out of the pool, for a submenu from an earlier build.</summary>
        void Discard()
        {
            pool.Remove(menu);
            foreach (DriftMenu sub in submenus)
            {
                sub.Discard();
            }
        }

        /// <summary>Text cut to at most max characters, ending in "..." when cut, so it fits beside what an item shows at its right.</summary>
        public static string Fit(string text, int max)
        {
            text = text ?? "";
            return text.Length <= max ? text : text.Substring(0, Math.Max(1, max - 3)).TrimEnd() + "...";
        }

        /// <summary>One item of a list submenu: its title, the text at its right, and its description.</summary>
        public struct ListEntry
        {
            public string Title, AltTitle, Description;
        }

        /// <summary>
        /// An item that opens a submenu of entries(), read each time it opens; selecting an entry calls pick with its index.
        /// With no entries, it shows empty, which can't be selected.
        /// </summary>
        public void AddList(string title, string description, Func<IList<ListEntry>> entries, Action<int> pick, string empty)
        {
            var sub = new DriftMenu(title.ToUpperInvariant(), pool);
            NativeSubmenuItem item = menu.AddSubMenu(sub.menu, Arrows);
            item.Title = title;
            item.Description = description;
            sub.menu.Shown += (sender, e) =>
            {
                sub.menu.Clear();
                IList<ListEntry> list = entries();
                for (int i = 0; i < list.Count; i++)
                {
                    int index = i;
                    var entry = new NativeItem(list[i].Title, list[i].Description, list[i].AltTitle);
                    entry.Activated += (s, a) => pick(index);
                    sub.menu.Add(entry);
                }
                if (list.Count == 0)
                {
                    sub.menu.Add(new NativeItem(empty) { Enabled = false });
                }
            };
            submenus.Add(sub);
        }

        /// <summary>A checkbox that shows get() and calls set() when the player changes it.</summary>
        public void AddToggle(string title, string description, Func<bool> get, Action<bool> set)
        {
            var item = new NativeCheckboxItem(title, description, get());
            item.CheckboxChanged += (sender, e) =>
            {
                if (!syncing)
                {
                    set(item.Checked);
                }
            };
            menu.Add(item);
            syncs.Add(() =>
            {
                bool on = get();
                if (item.Checked != on)
                {
                    item.Checked = on;
                }
            });
        }

        /// <summary>A choice of names, changed with left and right, or to the next by selecting it; get and set use its index.</summary>
        public void AddChoice(string title, string description, string[] names, Func<int> get, Action<int> set) =>
            AddChoice(title, description, names, null, get, set);

        /// <summary>A choice as above whose names are read each frame the menu is open.</summary>
        public void AddChoice(string title, string description, Func<string[]> names, Func<int> get, Action<int> set) =>
            AddChoice(title, description, names(), names, get, set);

        void AddChoice(string title, string description, string[] first, Func<string[]> names, Func<int> get, Action<int> set)
        {
            var item = new NativeListItem<string>(title, description, first);
            item.ItemChanged += (sender, e) =>
            {
                if (!syncing)
                {
                    set(item.SelectedIndex);
                }
            };
            item.Activated += (sender, e) => set((get() + 1) % item.Items.Count);
            menu.Add(item);
            syncs.Add(() =>
            {
                // The names first: the index can be one only the new names have.
                string[] now = names?.Invoke();
                if (now != null && now.Length == 0)
                {
                    now = new[] { "None" };
                }
                if (now != null && !now.SequenceEqual(item.Items))
                {
                    // Replaced whole, so the shown name changes too; runs while syncing, so no change is set. LemonUI checks
                    // the selected index against the new names as they're set, so it's moved into their range first.
                    int selected = Math.Max(0, Math.Min(item.SelectedIndex, now.Length - 1));
                    if (item.SelectedIndex != selected)
                    {
                        item.SelectedIndex = selected;
                    }
                    item.Items = new List<string>(now);
                    item.SelectedIndex = selected;
                }
                int i = get();
                if (i >= 0 && i < item.Items.Count && item.SelectedIndex != i)
                {
                    item.SelectedIndex = i;
                }
            });
        }

        /// <summary>
        /// An item that runs action when selected; title() is read each frame the menu is open, and alt(), shown at its right,
        /// too.
        /// </summary>
        public void AddAction(Func<string> title, string description, Action action, bool closeMenu, Func<string> alt = null)
        {
            var item = new NativeItem(title(), description);
            item.Activated += (sender, e) =>
            {
                if (closeMenu)
                {
                    menu.Visible = false;
                }
                action();
            };
            menu.Add(item);
            syncs.Add(() =>
            {
                string text = title();
                if (item.Title != text)
                {
                    item.Title = text;
                }
                string right = alt?.Invoke() ?? "";
                if (item.AltTitle != right)
                {
                    item.AltTitle = right;
                }
            });
        }

        /// <summary>Draws the menu and its submenus, and handles their input; call every frame.</summary>
        public void Process()
        {
            SyncVisible();
            pool.Process();
        }

        void SyncVisible()
        {
            if (menu.Visible && rebuild && builder != null)
            {
                Build(true);
            }
            if (menu.Visible)
            {
                Sync();
            }
            foreach (DriftMenu m in submenus)
            {
                m.SyncVisible();
            }
        }

        void Sync()
        {
            syncing = true;
            foreach (Action sync in syncs)
            {
                sync();
            }
            syncing = false;
        }
    }
}
