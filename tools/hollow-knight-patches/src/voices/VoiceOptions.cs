using System.Text;
using DualSouls.Mods;

namespace DualSouls.Voices
{
    public enum VoiceOption { Dampen, ScrollLock, AutoScroll, AutoScrollSpeed, DreamNail, BossShouts, Shop, Inventory }

    /// <summary>
    /// The lines of the Voices page below the volume: names, values, what each says about itself,
    /// when one cannot be changed, and where it stands (V2, row 34).
    ///
    /// The settings and their meaning come from Hallownest Vocalized
    /// (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized, MIT).
    /// </summary>
    public static class VoiceOptions
    {
        public const string VolumeHelp = "How loud the voices are, beside the game's own volumes";

        /// <summary>In the order of the page.</summary>
        public static readonly VoiceOption[] All =
        {
            VoiceOption.Dampen,
            VoiceOption.ScrollLock, VoiceOption.AutoScroll, VoiceOption.AutoScrollSpeed,
            VoiceOption.DreamNail, VoiceOption.BossShouts,
            VoiceOption.Shop, VoiceOption.Inventory,
        };

        // Places below the top of the page's content, in units of the game's menu pages. Those are drawn
        // at 0.7, so the screen ends at -1164. The Back button stays where the game has it, from -928 on.
        public const float RowStep = TweakMenuPresenterLayout.MaximumAdaptiveRowStep;
        public const float HelpY = -860f;
        public const float HelpHeight = 90f;
        public const float VolumeY = -80f;
        const float GroupGap = 18f;

        public static float RowY(int index)
        {
            float y = VolumeY;
            for (int i = 0; i <= index; i++) y -= RowStep + (StartsGroup(All[i]) ? GroupGap : 0f);
            return y;
        }

        static bool StartsGroup(VoiceOption option)
        {
            return option == VoiceOption.ScrollLock || option == VoiceOption.DreamNail || option == VoiceOption.Shop;
        }

        public static string Label(VoiceOption option)
        {
            switch (option)
            {
                case VoiceOption.Dampen: return "DAMPEN AUDIO";
                case VoiceOption.ScrollLock: return "SCROLL LOCK";
                case VoiceOption.AutoScroll: return "AUTO SCROLL";
                case VoiceOption.AutoScrollSpeed: return "AUTO SCROLL SPEED";
                case VoiceOption.DreamNail: return "DREAM NAIL DIALOGUE";
                case VoiceOption.BossShouts: return "AUTOMATIC BOSS SHOUTS";
                case VoiceOption.Shop: return "SHOP DESCRIPTIONS";
                default: return "INVENTORY DESCRIPTIONS";
            }
        }

        /// <summary>The setting cannot be changed now. What was chosen before is kept.</summary>
        public static bool Locked(VoiceOption option, VoiceSettings settings, bool dampenAllowed)
        {
            if (option == VoiceOption.BossShouts) return settings.DreamNail;
            return option == VoiceOption.Dampen && !dampenAllowed;
        }

        /// <summary>What applies now, also while the setting is locked.</summary>
        public static string Value(VoiceOption option, VoiceSettings settings, bool dampenAllowed)
        {
            if (option == VoiceOption.AutoScrollSpeed) return settings.AutoScrollSpeed.ToString().ToUpperInvariant();
            bool on = Get(option, settings);
            if (option == VoiceOption.BossShouts && settings.DreamNail) on = true;
            if (option == VoiceOption.Dampen && !dampenAllowed) on = false;
            return on ? "ON" : "OFF";
        }

        public static string Help(VoiceOption option, VoiceSettings settings, bool dampenAllowed)
        {
            bool locked = Locked(option, settings, dampenAllowed);
            switch (option)
            {
                case VoiceOption.Dampen:
                    return locked
                        ? "Needs the game's master, sound and music volume at 9 or 10, and none above the voice volume"
                        : "Lowers the game's sound while a voice speaks";
                case VoiceOption.ScrollLock: return "A line you hear for the first time cannot be skipped";
                case VoiceOption.AutoScroll: return "Turns the page when its recording has ended";
                case VoiceOption.AutoScrollSpeed: return "How long Auto Scroll waits before it turns the page";
                case VoiceOption.DreamNail: return "Speaks the thoughts you read with the Dream Nail";
                case VoiceOption.BossShouts:
                    return locked
                        ? "Bosses already shout while Dream Nail Dialogue is on. Turn that off to change this"
                        : "Bosses shout in a fight without the Dream Nail";
                case VoiceOption.Shop: return "Speaks the descriptions in shops";
                default: return "Speaks the descriptions in the inventory, the charms and the Hunter's Journal";
            }
        }

        /// <summary>One step on (1) or back (-1), from the last value on to the first. False when it is locked.</summary>
        public static bool Change(VoiceOption option, VoiceSettings settings, bool dampenAllowed, int step)
        {
            if (Locked(option, settings, dampenAllowed)) return false;
            switch (option)
            {
                case VoiceOption.Dampen: settings.Dampen = !settings.Dampen; break;
                case VoiceOption.ScrollLock: settings.ScrollLock = !settings.ScrollLock; break;
                case VoiceOption.AutoScroll: settings.AutoScroll = !settings.AutoScroll; break;
                case VoiceOption.AutoScrollSpeed:
                    const int count = (int)VoiceScrollSpeed.Slow + 1;
                    settings.AutoScrollSpeed = (VoiceScrollSpeed)(((int)settings.AutoScrollSpeed + step + count) % count);
                    break;
                case VoiceOption.DreamNail: settings.DreamNail = !settings.DreamNail; break;
                case VoiceOption.BossShouts: settings.BossShouts = !settings.BossShouts; break;
                case VoiceOption.Shop: settings.Shop = !settings.Shop; break;
                default: settings.Inventory = !settings.Inventory; break;
            }
            return true;
        }

        public static string Describe(VoiceSettings settings, bool dampenAllowed)
        {
            var text = new StringBuilder();
            foreach (VoiceOption option in All)
            {
                if (text.Length > 0) text.Append(',');
                text.Append(option).Append(':').Append(Value(option, settings, dampenAllowed));
                if (Locked(option, settings, dampenAllowed)) text.Append("(locked)");
            }
            return text.ToString();
        }

        static bool Get(VoiceOption option, VoiceSettings settings)
        {
            switch (option)
            {
                case VoiceOption.Dampen: return settings.Dampen;
                case VoiceOption.ScrollLock: return settings.ScrollLock;
                case VoiceOption.AutoScroll: return settings.AutoScroll;
                case VoiceOption.DreamNail: return settings.DreamNail;
                case VoiceOption.BossShouts: return settings.BossShouts;
                case VoiceOption.Shop: return settings.Shop;
                default: return settings.Inventory;
            }
        }
    }
}
