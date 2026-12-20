namespace DriftPhysics
{
    /// <summary>
    /// A gamepad combination, with no game calls: it counts while its buttons are all held; in order, only when its last
    /// button went down while the others were held.
    /// </summary>
    sealed class PadCombo
    {
        bool lastHeld, armed;
        bool[] taken = System.Array.Empty<bool>();

        /// <summary>The combination counts this frame.</summary>
        public bool Counts { get; private set; }

        /// <summary>The button at index, in the binding's order, is still held since the combination last counted.</summary>
        public bool Taken(int index) => index < taken.Length && taken[index];

        /// <summary>
        /// The game's action on the button at index is blocked this frame, after Update: for a button whose press would
        /// complete the combination, before it's pressed, since the game reads a press before the mod can block it; while
        /// the combination counts; and while the button is taken.
        /// </summary>
        public bool Blocks(bool[] held, int index, bool ordered)
        {
            bool others = true;
            for (int i = 0; i < held.Length; i++)
            {
                others &= i == index || held[i];
            }
            // In order, only the last button completes the combination, and only pressed after the others.
            bool completes = ordered ? index == held.Length - 1 && others && !held[index] : others;
            return completes || Counts || Taken(index);
        }

        /// <summary>Takes each button's state this frame, in the binding's order; returns Counts.</summary>
        public bool Update(bool[] held, bool ordered)
        {
            bool all = held.Length > 0;
            bool others = true;
            for (int i = 0; i < held.Length; i++)
            {
                all &= held[i];
                if (i < held.Length - 1)
                {
                    others &= held[i];
                }
            }
            bool last = held.Length > 0 && held[held.Length - 1];
            if (last && !lastHeld)
            {
                armed = others;
            }
            armed &= all;
            lastHeld = last;
            Counts = ordered ? armed : all;
            if (taken.Length != held.Length)
            {
                taken = new bool[held.Length];
            }
            for (int i = 0; i < held.Length; i++)
            {
                taken[i] = held[i] && (taken[i] || Counts);
            }
            return Counts;
        }
    }
}
