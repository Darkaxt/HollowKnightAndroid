using System;
using System.Collections.Generic;
using System.Reflection;

namespace DualSouls.Saves
{
    /// <summary>
    /// Loads a save into the object that the running game already holds. Parts that live as long as the
    /// game, such as the money counter and the inventory, keep the object they started with; a new one
    /// would leave them reading and writing data that no longer belongs to the save (#162).
    /// </summary>
    public static class LiveSave
    {
        /// <summary>Gives <paramref name="live"/> every value of <paramref name="loaded"/> and returns the one to load.</summary>
        public static T Fill<T>(T live, T loaded) where T : class
        {
            if (live == null || loaded == null || ReferenceEquals(live, loaded)) return loaded;
            if (live.GetType() != loaded.GetType()) return loaded;
            for (Type type = live.GetType(); type != null && type != typeof(object); type = type.BaseType)
                foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Public |
                                                           BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    // Who listens to the object is not part of a save.
                    if (typeof(Delegate).IsAssignableFrom(field.FieldType)) continue;
                    field.SetValue(live, field.GetValue(loaded));
                }
            return live;
        }

        /// <summary>Splits loaded blue masks into poisoned (clamped to wanted) and ordinary counts; old states store 0.</summary>
        public static void SplitBlueMasks(int storedPoison, int wantedBlue, out int poison, out int ordinary)
        {
            int wanted = wantedBlue > 0 ? wantedBlue : 0;
            poison = storedPoison > 0 ? (storedPoison < wanted ? storedPoison : wanted) : 0;
            ordinary = wanted - poison;
        }

        const char Ordinary = 'o', Poisoned = 'p';

        /// <summary>
        /// The blue masks from left to right as text for a save state, from each mask's place and whether it is
        /// poisoned. Empty when fewer masks were found than the save counts: the counts have to do then.
        /// </summary>
        public static string BlueMaskOrder(IEnumerable<KeyValuePair<int, bool>> masks, int count)
        {
            var row = new List<KeyValuePair<int, bool>>(masks);
            if (count <= 0 || row.Count < count) return "";
            row.Sort((a, b) => a.Key.CompareTo(b.Key));
            var order = new char[count];
            // A mask that is just breaking is no longer counted, and stands behind the others.
            for (int i = 0; i < count; i++) order[i] = row[i].Value ? Poisoned : Ordinary;
            return new string(order);
        }

        /// <summary>
        /// Which of the loaded blue masks are poisoned, from left to right. A state without a usable order, such as
        /// one saved before there was one, gives the poisoned masks first.
        /// </summary>
        public static bool[] PoisonedMasks(string order, int storedPoison, int wantedBlue)
        {
            int poison, ordinary;
            SplitBlueMasks(storedPoison, wantedBlue, out poison, out ordinary);
            var masks = new bool[poison + ordinary];
            bool usable = order != null && order.Length == masks.Length;
            for (int i = 0; usable && i < masks.Length; i++) usable = order[i] == Ordinary || order[i] == Poisoned;
            for (int i = 0; i < masks.Length; i++) masks[i] = usable ? order[i] == Poisoned : i < poison;
            return masks;
        }
    }
}
