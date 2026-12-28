namespace DualSouls.DualScreen
{
    /// <summary>
    /// True from the lower screen's first drawn frame until Unity has worked with its surface for a few
    /// frames. Android creates that surface on its own thread; when the main thread then stands still for
    /// a second or more, as preparing all shaders does, Unity's graphics thread draws to a screen that is
    /// only half set up and the game crashes (#176). Long work asks here first.
    /// </summary>
    public static class SurfaceArrival
    {
        public static bool Pending { get; private set; }

        public static void Begin() { Pending = true; }
        public static void End() { Pending = false; }
    }
}
