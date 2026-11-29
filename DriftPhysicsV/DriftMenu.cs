using System;
using System.Collections.Generic;
using LemonUI;
using LemonUI.Menus;

namespace DriftPhysics
{
    /// <summary>
    /// The in-game menu: module toggles and actions, drawn with LemonUI. Items read their state from the script each
    /// frame the menu is open, so hotkeys and the menu stay in step.
    /// </summary>
    sealed class DriftMenu
    {
        readonly ObjectPool pool = new ObjectPool();
        readonly NativeMenu menu;
        readonly List<(NativeCheckboxItem Item, Func<bool> Get)> toggles = new List<(NativeCheckboxItem, Func<bool>)>();
        readonly List<(NativeItem Item, Func<string> Title)> titles = new List<(NativeItem, Func<string>)>();
        bool syncing;

        public DriftMenu(string subtitle)
        {
            menu = new NativeMenu("DriftPhysicsV", subtitle);
            pool.Add(menu);
        }

        public bool Visible
        {
            get => menu.Visible;
            set
            {
                if (value)
                {
                    Sync();
                }
                menu.Visible = value;
            }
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
            toggles.Add((item, get));
        }

        /// <summary>An item that runs action when selected; title() is read each frame the menu is open.</summary>
        public void AddAction(Func<string> title, string description, Action action, bool closeMenu)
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
            titles.Add((item, title));
        }

        /// <summary>Draws the menu and handles its input; call every frame.</summary>
        public void Process()
        {
            if (menu.Visible)
            {
                Sync();
            }
            pool.Process();
        }

        void Sync()
        {
            syncing = true;
            foreach (var (item, get) in toggles)
            {
                bool on = get();
                if (item.Checked != on)
                {
                    item.Checked = on;
                }
            }
            foreach (var (item, title) in titles)
            {
                string text = title();
                if (item.Title != text)
                {
                    item.Title = text;
                }
            }
            syncing = false;
        }
    }
}
