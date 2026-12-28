#if UNITY_ANDROID && !UNITY_EDITOR
using System.Reflection;
using System.Text;
using DualSouls.Mods.HollowKnight;
using HollowKnightPatches.Lower;

// [Q] QA commands for charms and for the Delicate Flower: Hollow Knight's side of Silksong's
// `crest` and `delivery`. For disposable saves.
public partial class HKDualScreen
{
    static string CommandCharm(string[] a, GameManager gm)
    {
        var pd = PlayerData.instance;
        if (pd == null) return "error no PlayerData";
        if (a.Length == 1) return HkCharmPresets.Report(false);
        int id;
        switch (a[1])
        {
            case "list": return HkCharmPresets.Report(true);
            case "equip":
                if (a.Length != 3 || !int.TryParse(a[2], out id)) return "error charm equip <id>";
                return SaveSlotGuard(gm) ?? HkCharmPresets.Toggle(id);
            case "give":
            {
                if (a.Length < 3) return "error charm give <id>...";
                string guard = SaveSlotGuard(gm);
                if (guard != null) return guard;
                var sb = new StringBuilder("ok");
                for (int i = 2; i < a.Length; i++)
                {
                    FieldInfo f = int.TryParse(a[i], out id)
                        ? typeof(PlayerData).GetField("gotCharm_" + id, BindingFlags.Public | BindingFlags.Instance) : null;
                    if (f == null || f.FieldType != typeof(bool)) { sb.Append(' ').Append(a[i]).Append("=?"); continue; }
                    f.SetValue(pd, true);
                    sb.Append(' ').Append(id).Append("=owned");
                }
                return sb.ToString();
            }
            default: return "error charm [list|equip <id>|give <id>...]";
        }
    }

    // #39: hand the Knight the flower, hurt him through the game's own damage path, and ask what the
    // Stag and the Dreamgate ask when they arrive. Each reply ends with the state of the flower.
    static string CommandDelivery(string[] a, GameManager gm)
    {
        const string usage = "error delivery <list|give|hit [masks]|break|state>";
        var pd = PlayerData.instance;
        if (a.Length < 2) return usage;
        if (pd == null) return "error no PlayerData";
        string guard = SaveSlotGuard(gm), result = "ok";
        if (guard != null) return guard;
        switch (a[1])
        {
            case "list": result = "ok Delicate Flower"; break;
            case "state": break;
            case "give":
                pd.SetBool("hasXunFlower", true);
                pd.SetBool("xunFlowerBroken", false);
                break;
            case "hit":
            {
                var hero = HeroController.UnsafeInstance;
                if (hero == null) return "error no HeroController";
                int masks = 1;
                if (a.Length > 2 && (!int.TryParse(a[2], out masks) || masks < 1)) return "error delivery hit [masks]";
                int before = pd.health;
                hero.TakeDamage(hero.gameObject, GlobalEnums.CollisionSide.left, masks, 1);
                result = "ok health=" + before + "->" + pd.health;
                break;
            }
            case "break": result = "ok " + HollowKnightEasyDeliveries.Travel(); break;
            default: return usage;
        }
        return result + " | " + HollowKnightEasyDeliveries.Report();
    }
}
#endif
