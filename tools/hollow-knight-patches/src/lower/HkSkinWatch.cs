namespace HollowKnightPatches.Lower
{
    /// <summary>
    /// Tells its owner once that a skin was applied, replaced or removed, so it fetches its pictures from
    /// the game again. The stamp is HollowKnightSkinRuntime.SkinStamp. Unity-free for the host tests.
    /// </summary>
    public sealed class HkSkinWatch
    {
        int _seen;

        public bool Changed(int stamp)
        {
            if (stamp == _seen) return false;
            _seen = stamp;
            return true;
        }
    }
}
