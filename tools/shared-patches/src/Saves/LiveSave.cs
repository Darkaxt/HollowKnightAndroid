using System;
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
    }
}
