using System;

namespace DualSouls.Mods
{
    public enum TweakMenuFocusKind
    {
        Group,
        Row,
        Reset,
        Voices,
        Back,
    }

    public readonly struct TweakMenuFocusTarget : IEquatable<TweakMenuFocusTarget>
    {
        TweakMenuFocusTarget(TweakMenuFocusKind kind, int rowIndex)
        {
            Kind = kind;
            RowIndex = rowIndex;
        }

        public TweakMenuFocusKind Kind { get; }
        public int RowIndex { get; }

        public static TweakMenuFocusTarget Group =>
            new TweakMenuFocusTarget(TweakMenuFocusKind.Group, -1);
        public static TweakMenuFocusTarget Reset =>
            new TweakMenuFocusTarget(TweakMenuFocusKind.Reset, -1);
        public static TweakMenuFocusTarget Voices =>
            new TweakMenuFocusTarget(TweakMenuFocusKind.Voices, -1);
        public static TweakMenuFocusTarget Back =>
            new TweakMenuFocusTarget(TweakMenuFocusKind.Back, -1);
        public static TweakMenuFocusTarget Row(int index)
        {
            if (index < 0) throw new ArgumentOutOfRangeException(nameof(index));
            return new TweakMenuFocusTarget(TweakMenuFocusKind.Row, index);
        }

        public bool Equals(TweakMenuFocusTarget other) =>
            Kind == other.Kind && RowIndex == other.RowIndex;
        public override bool Equals(object obj) =>
            obj is TweakMenuFocusTarget other && Equals(other);
        public override int GetHashCode()
        {
            unchecked { return ((int)Kind * 397) ^ RowIndex; }
        }
        public static bool operator ==(
            TweakMenuFocusTarget left,
            TweakMenuFocusTarget right) => left.Equals(right);
        public static bool operator !=(
            TweakMenuFocusTarget left,
            TweakMenuFocusTarget right) => !left.Equals(right);
    }

    /// <summary>
    /// Circular native-menu focus order: category, each descriptor row, reset, back.
    /// Presenters map row targets through their current scrolling window.
    /// </summary>
    public static class TweakMenuFocusGraph
    {
        public static TweakMenuFocusTarget Move(
            TweakMenuFocusTarget current,
            int delta,
            int rowCount) => Move(current, delta, rowCount, includeVoices: false);

        public static TweakMenuFocusTarget Move(
            TweakMenuFocusTarget current,
            int delta,
            int rowCount,
            bool includeVoices)
        {
            if (rowCount < 0) throw new ArgumentOutOfRangeException(nameof(rowCount));
            TweakMenuFocusTarget normalized = Normalize(current, rowCount, includeVoices);
            if (delta == 0) return normalized;

            int count = rowCount + (includeVoices ? 4 : 3);
            int position = Position(normalized, rowCount, includeVoices);
            int step = delta > 0 ? 1 : -1;
            int next = (position + step) % count;
            if (next < 0) next += count;
            return Target(next, rowCount, includeVoices);
        }

        static TweakMenuFocusTarget Normalize(
            TweakMenuFocusTarget target,
            int rowCount,
            bool includeVoices)
        {
            if (target.Kind == TweakMenuFocusKind.Voices && !includeVoices)
                return TweakMenuFocusTarget.Back;
            if (target.Kind != TweakMenuFocusKind.Row) return target;
            if (rowCount == 0) return TweakMenuFocusTarget.Reset;
            if (target.RowIndex < rowCount) return target;
            return TweakMenuFocusTarget.Row(rowCount - 1);
        }

        static int Position(TweakMenuFocusTarget target, int rowCount, bool includeVoices)
        {
            switch (target.Kind)
            {
                case TweakMenuFocusKind.Row:
                    return target.RowIndex + 1;
                case TweakMenuFocusKind.Reset:
                    return rowCount + 1;
                case TweakMenuFocusKind.Voices:
                    return rowCount + 2;
                case TweakMenuFocusKind.Back:
                    return rowCount + (includeVoices ? 3 : 2);
                default:
                    return 0;
            }
        }

        static TweakMenuFocusTarget Target(int position, int rowCount, bool includeVoices)
        {
            if (position == 0) return TweakMenuFocusTarget.Group;
            if (position <= rowCount) return TweakMenuFocusTarget.Row(position - 1);
            if (position == rowCount + 1) return TweakMenuFocusTarget.Reset;
            if (includeVoices && position == rowCount + 2) return TweakMenuFocusTarget.Voices;
            return TweakMenuFocusTarget.Back;
        }
    }
}
