using System;
using System.Collections.Generic;
using System.Linq;
using LemonUI;
using LemonUI.Menus;

namespace DriftPhysics
{
    /// <summary>
    /// The in-game menu: module toggles, choices, actions, and submenus, drawn with LemonUI. Items read their state from the
    /// script each frame the menu is open, so hotkeys and the menu stay in step.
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

        /// <summary>The subtitle shows in capitals, after prefix as it is.</summary>
        public DriftMenu(string subtitle, string prefix = "") : this(prefix + subtitle.ToUpperInvariant(), new ObjectPool())
        {
        }

        DriftMenu(string name, ObjectPool pool)
        {
            this.pool = pool;
            menu = new NativeMenu("DriftPhysicsV", name) { KeepNameCasing = true };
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
            sub.menu.Shown += (sender, e) => sub.Sync();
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

        /// <summary>
        /// An item that opens a submenu whose items build adds each time it opens, and after Rebuild; build adds toggles,
        /// choices, and actions, not submenus.
        /// </summary>
        public void AddBuiltMenu(string title, string description, Action<DriftMenu> build)
        {
            var sub = new DriftMenu(title.ToUpperInvariant(), pool) { builder = build };
            NativeSubmenuItem item = menu.AddSubMenu(sub.menu, Arrows);
            item.Title = title;
            item.Description = description;
            sub.menu.Shown += (sender, e) => sub.Build();
            submenus.Add(sub);
        }

        /// <summary>Builds this submenu again in the next frame, for items that came or went.</summary>
        public void Rebuild() => rebuild = true;

        void Build()
        {
            rebuild = false;
            menu.Clear();
            syncs.Clear();
            builder(this);
            Sync();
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
        public void AddChoice(string title, string description, string[] names, Func<int> get, Action<int> set)
        {
            var item = new NativeListItem<string>(title, description, names);
            item.ItemChanged += (sender, e) =>
            {
                if (!syncing)
                {
                    set(item.SelectedIndex);
                }
            };
            item.Activated += (sender, e) => set((get() + 1) % names.Length);
            menu.Add(item);
            syncs.Add(() =>
            {
                int i = get();
                if (i >= 0 && item.SelectedIndex != i)
                {
                    item.SelectedIndex = i;
                }
            });
        }

        /// <summary>A choice as above whose names are read each frame the menu is open.</summary>
        public void AddChoice(string title, string description, Func<string[]> names, Func<int> get, Action<int> set)
        {
            string[] first = names();
            AddChoice(title, description, first, get, set);
            var item = (NativeListItem<string>)menu.Items[menu.Items.Count - 1];
            syncs.Add(() =>
            {
                string[] now = names();
                if (!now.SequenceEqual(item.Items))
                {
                    // Replaced whole, so the shown name changes too; runs while syncing, so no change is set.
                    int selected = item.SelectedIndex;
                    item.Items = new List<string>(now);
                    item.SelectedIndex = Math.Min(selected, now.Length - 1);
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
                Build();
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
