using System;
using System.Text;

namespace DualSouls.Skins
{
    /// <summary>What both Skins pages write: rows, descriptions, and the one line about the last change.</summary>
    public static class NativeSkinMenuText
    {
        public const string Applying = "APPLYING CHANGE";
        public const string NotConfirmed = "CHANGE NOT CONFIRMED · REOPEN SKINS";
        const string FailedPrefix = "CHANGE FAILED";

        public static string Failed(string reason) => FailedPrefix + " · " + reason;
        public static bool IsFailure(string status) => status.StartsWith(FailedPrefix, StringComparison.Ordinal);
        public static string Unavailable(string reason) => "SKINS UNAVAILABLE · " + reason;
        public static string Busy(bool readBefore) => readBefore ? "SKIN LIBRARY BUSY · RETRYING" : "LOADING SKINS";

        /// <summary>The answer to a change stays until the next one; the last rotation does not replace it.</summary>
        public static bool IsAboutAChange(string status, string refusal) =>
            status.StartsWith("CHANGE", StringComparison.Ordinal) || (refusal != null && status == refusal);

        /// <summary>A change is applied only when the submitted row reads differently: the configuration also
        /// moves on deaths and result reports.</summary>
        public static string ChangeResult(NativeSkinMenuModel menu, bool configurationChanged, int row,
            string before, string refusal)
        {
            bool applied = configurationChanged && row >= 0 && row < menu.Rows.Count && menu.Rows[row].Value != before;
            if (!applied) return refusal ?? "CHANGE NOT APPLIED · TRY AGAIN";
            string value = menu.Rows[row].Value;
            return "CHANGE SAVED · " + menu.Rows[row].Label + " · " + (string.IsNullOrEmpty(value) ? "CLEARED" : value);
        }

        // One short line: internal operation/feature hashes stay in the native evidence log.
        public static string Evidence(string state, string status, string detail)
        {
            if (state == "TERMINAL" && !string.IsNullOrEmpty(status))
            {
                string value = "LAST ROTATION · " + status;
                detail = detail ?? "";
                if (detail.Length > 40) detail = detail.Substring(0, 40) + "...";
                return detail.Length == 0 ? value : value + " · " + detail;
            }
            return state == "UNREADABLE" ? "SKIN RESULT UNREADABLE" : "WAITING FOR GAME TO APPLY";
        }

        public static string Row(NativeSkinMenuRow row) =>
            row.Label.ToUpperInvariant() + (string.IsNullOrEmpty(row.Value) ? "" : "     " + row.Value);

        public static string FocusDescription(NativeSkinMenuModel menu)
        {
            if (menu == null) return "The installed skin library is unavailable.";
            switch (menu.Selected.Kind)
            {
                case NativeSkinMenuRowKind.Mode:
                    return "Choose whether skins are off, fixed, or rotating.";
                case NativeSkinMenuRowKind.Sprites:
                    return "Choose which sprites use installed skins.";
                case NativeSkinMenuRowKind.Skin:
                    return "Select this installed skin for the current mode.";
                case NativeSkinMenuRowKind.Back:
                    return "Return to Options.";
                default:
                    return "No compatible installed skins were found.";
            }
        }

        /// <summary>The page as the test command prints it, one line per row.</summary>
        public static string Report(NativeSkinMenuModel menu, bool ready, bool inFlight, string status)
        {
            var report = new StringBuilder();
            report.Append("ready=").Append(ready).Append(" inflight=").Append(inFlight)
                .Append(" status=").Append(status).Append('\n');
            for (int row = 0; row < menu.Rows.Count; row++)
                report.Append(row).Append(row == menu.SelectedRowIndex ? " > " : "   ")
                    .Append(menu.Rows[row].Label).Append(" = ").Append(menu.Rows[row].Value).Append('\n');
            return report.ToString();
        }
    }
}
