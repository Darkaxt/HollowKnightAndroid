#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HutongGames.PlayMaker;
using UnityEngine;
using UnityEngine.Audio;

namespace DualSouls.Voices
{
    using Scene = UnityEngine.SceneManagement.Scene;
    using SceneManager = UnityEngine.SceneManagement.SceneManager;

    /// <summary>
    /// Pale Lurker once it is beaten (V15, row 49): it gives up instead of dying, asks for a treasure and keeps the
    /// flower. Without the flower it digs itself in and fights again on the next visit, so its key stays within
    /// reach. With it, the game records it as beaten and gets its key, and on later visits it sits in its room.
    ///
    /// Does the work of Hallownest Vocalized's PaleFlower
    /// (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized, MIT).
    /// </summary>
    internal sealed class VoiceLurkerNpc : MonoBehaviour
    {
        const string EnemyName = "Pale Lurker", RoomObject = "Lurker Control", BodyName = "Corpse Pale Lurker";
        const string FightFsm = "Lurker Control", KeyName = "Shiny Item Key";
        const string DigState = "Dig 1", DiggingState = "Dig 2", DormantState = "Dormant";
        const string GatesOpen = "SHINY PICKED UP";
        const int EnemyLayer = 11, PersonLayer = 13, DreamLayer = 19;
        const float TalkDistance = 2f, TalkReach = 3.5f, TalkHeight = 2.5f, PromptHeight = 2.6f;
        const float FallLimit = 5f, Gravity = 2f;
        static readonly Vector2 HomePosition = new Vector2(224.6f, 52.5f);

        static VoiceLurkerNpc _current;
        static string _problem;

        readonly VoiceTalk _talk = new VoiceTalk();
        readonly VoicePrompt _prompt = new VoicePrompt();
        readonly List<GameObject> _hidden = new List<GameObject>();

        VoiceLurkerArt _art;
        tk2dSpriteAnimator _animator;
        Rigidbody2D _body;
        Collider2D _collider;
        HealthManager _health;
        DamageHero _touch;
        PlayMakerFSM _fight;
        GameObject _corpse; // the body we hid
        int _touchDamage, _repeated;
        bool _home, _peaceful, _settled, _talking, _turning;

        public static string Report
        {
            get
            {
                PlayerData pd = PlayerData.instance;
                return "flower=" + HasFlower + (pd == null ? "" : " beaten=" + pd.killedPaleLurker + " key=" + pd.gotLurkerKey +
                        " carries=" + (!pd.hasXunFlower ? "no" : pd.xunFlowerBroken ? "broken" : "whole")) +
                    " woven=" + VoiceDreamNailHooks.DeathWoven + " pictures=" + (VoiceLurkerArt.Missing() ?? "ok") +
                    " here=" + (_current == null ? "no" : _current._home ? "home" : _current._peaceful ? "gave up" : "leaving") +
                    (_current == null ? "" : " prompt=" + _current._prompt.Kind) + " problem=" + (_problem ?? "none");
            }
        }

        static bool HasFlower { get { return VoiceLurker.HasFlower(key => VoiceSaveDataHost.Store.Get(key)); } }

        static void Keep(string key, string value) { VoiceSaveDataHost.Store.Set(key, value); }

        // ── Beaten ─────────────────────────────────────────────────────────

        /// <summary>True when this enemy is not to die now. Everything needed is checked before the game is changed.</summary>
        public static bool Spares(HealthManager enemy)
        {
            if (enemy == null || enemy.gameObject.name != EnemyName) return false;
            var npc = enemy.GetComponent<VoiceLurkerNpc>();
            if (npc != null) return npc._peaceful;
            if (enemy.isDead || HasFlower || SceneManager.GetActiveScene().name != VoiceLurker.SceneName) return false;
            _problem = CannotSpare(enemy.gameObject);
            if (_problem != null) return false;
            VoiceLurkerArt art = VoiceLurkerArt.Load(enemy.gameObject);
            if (art == null)
            {
                _problem = "unusable pictures";
                return false;
            }
            npc = enemy.gameObject.AddComponent<VoiceLurkerNpc>();
            npc.Take(art);
            npc.GiveUp();
            return true;
        }

        static string CannotSpare(GameObject lurker)
        {
            if (!HollowKnightVoices.TellsStory(VoiceLurker.FirstRecording)) return "no recordings or no language hook";
            string missing = VoiceLurkerArt.Missing() ?? VoiceTalk.Problem();
            if (missing != null) return missing;
            PlayMakerFSM fight = FSMUtility.LocateFSM(lurker, FightFsm);
            if (fight == null || !fight.Fsm.Initialized) return "no " + FightFsm;
            foreach (string state in new[] { DigState, DiggingState, DormantState })
                if (VoiceStep.Find(fight, state) == null) return "no " + state;
            return FindKey(lurker) == null ? "no " + KeyName : null;
        }

        // The game makes the body beforehand and keeps it, switched off, inside the enemy.
        static Transform FindKey(GameObject lurker)
        {
            foreach (Transform child in lurker.GetComponentsInChildren<Transform>(true))
                if (child.name == KeyName) return child;
            return null;
        }

        void Take(VoiceLurkerArt art)
        {
            _current = this;
            _art = art;
            _animator = GetComponent<tk2dSpriteAnimator>();
            _body = GetComponent<Rigidbody2D>();
            _collider = GetComponent<Collider2D>();
            _health = GetComponent<HealthManager>();
            _touch = GetComponent<DamageHero>();
            _touchDamage = _touch != null ? _touch.damageDealt : 0;
        }

        void GiveUp()
        {
            _peaceful = true;
            _fight = FSMUtility.LocateFSM(gameObject, FightFsm);
            _fight.enabled = false;
            _health.enabled = false;
            if (_touch != null) _touch.damageDealt = 0;
            foreach (Transform child in transform)
            {
                if (!child.gameObject.activeSelf) continue;
                child.gameObject.SetActive(false);
                _hidden.Add(child.gameObject);
            }
            _collider.enabled = true;
            _body.isKinematic = false;
            _body.gravityScale = Gravity;
            _body.velocity = new Vector2(7f * transform.localScale.x, 10f);
            _animator.Play("Death Air");
            var flash = GetComponent<SpriteFlash>();
            if (flash != null) flash.flashWhiteLong();
            GameManager.instance.FreezeMoment(2);
            Run(Fall());
        }

        IEnumerator Fall()
        {
            yield return Burst();
            float limit = Time.time + FallLimit;
            // It slides to a stop; a slow moment at the top of its flight is not one.
            for (int still = 0; still < 5 && Time.time < limit;)
            {
                yield return new WaitForFixedUpdate();
                _body.velocity = new Vector2(_body.velocity.x * 0.97f, _body.velocity.y);
                still = _body.velocity.sqrMagnitude < 0.25f ? still + 1 : 0;
            }
            Settle();
            yield return PlayOnce(_animator.GetClipByName("Land"));
            _animator.Play("Idle");
            QuietMusic();
            _turning = _settled = true;
        }

        // What the game shows when it hits something without infection, as the original does here.
        IEnumerator Burst()
        {
            var effects = GetComponent<EnemyHitEffectsUninfected>();
            if (effects == null || PlayerData.instance.xunFlowerBroken) yield break;
            var fling = new FlingUtils.Config
            {
                AmountMin = 20, AmountMax = 30, SpeedMin = 20f, SpeedMax = 35f, AngleMin = 140f, AngleMax = 220f,
            };
            for (int i = 0; i < 4; i++)
            {
                fling.Prefab = effects.slashEffectGhost1;
                FlingUtils.SpawnAndFling(fling, transform, effects.effectOrigin);
                fling.Prefab = effects.slashEffectGhost2;
                FlingUtils.SpawnAndFling(fling, transform, effects.effectOrigin);
                yield return null;
            }
        }

        void QuietMusic()
        {
            FieldInfo field = typeof(EnemyDeathEffects).GetField(
                "audioSnapshotOnDeath", BindingFlags.Instance | BindingFlags.NonPublic);
            var effects = GetComponent<EnemyDeathEffects>();
            var quiet = field != null && effects != null ? field.GetValue(effects) as AudioMixerSnapshot : null;
            if (quiet != null) quiet.TransitionTo(2f);
        }

        void Settle()
        {
            gameObject.layer = PersonLayer;
            _body.isKinematic = false;
            _body.velocity = Vector2.zero;
            _body.gravityScale = 0f;
            _collider.isTrigger = true;
            // The Dream Nail finds the thoughts of people on a layer of their own.
            var dream = new GameObject("Voices Dream Dialogue") { layer = DreamLayer };
            dream.transform.SetParent(transform, false);
            var area = dream.AddComponent<BoxCollider2D>();
            area.isTrigger = true;
            area.size = new Vector2(2f, 3f);
            dream.AddComponent<VoiceLurkerDream>().Hit = DreamHit;
        }

        // ── At home ────────────────────────────────────────────────────────

        public static void SceneChanged(Scene room)
        {
            if (room.name != VoiceLurker.SceneName) return;
            PlayerData pd = PlayerData.instance;
            if (pd == null || !VoiceLurker.IsHome(HasFlower, pd.killedPaleLurker)) return;
            _problem = VoiceLurkerArt.Missing() ?? VoiceTalk.Problem();
            if (_problem == null && !HollowKnightVoiceHooks.LanguageWoven) _problem = "no language hook";
            GameObject corpse = null;
            Transform lurker = null;
            foreach (GameObject root in room.GetRootGameObjects())
            {
                if (root.name == RoomObject) lurker = root.transform.Find(EnemyName);
                else if (root.name == BodyName) corpse = root;
            }
            if (_problem == null && lurker == null) _problem = "no " + EnemyName;
            VoiceLurkerArt art = _problem == null ? VoiceLurkerArt.Load(lurker.gameObject) : null;
            if (art == null)
            {
                _problem = _problem ?? "unusable pictures";
                return;
            }
            var npc = lurker.gameObject.AddComponent<VoiceLurkerNpc>();
            npc.Take(art);
            npc.StayHome();
            if (corpse == null || !corpse.activeSelf || !VoiceLurker.HidesBody(true, pd.killedPaleLurker, pd.gotLurkerKey)) return;
            corpse.SetActive(false);
            npc._corpse = corpse;
        }

        // The fighter was never awake in this visit. What would fight is taken away before it wakes.
        void StayHome()
        {
            _home = _peaceful = true;
            foreach (PlayMakerFSM fsm in GetComponents<PlayMakerFSM>()) DestroyImmediate(fsm);
            foreach (Transform child in transform) child.gameObject.SetActive(false);
            _health.enabled = false;
            if (_touch != null) _touch.damageDealt = 0;
            transform.SetParent(null, true);
            transform.position = new Vector3(HomePosition.x, HomePosition.y, transform.position.z);
            transform.localScale = Vector3.one;
            Settle();
            gameObject.SetActive(true);
            _animator.Play(_art.Idle);
            _settled = true;
        }

        // ── Every frame ────────────────────────────────────────────────────

        // The key is picked up with the same button, so it comes first.
        bool Listens
        {
            get { return _settled && _peaceful && !_talking && (_home || !HasFlower || PlayerData.instance.gotLurkerKey); }
        }

        void Update()
        {
            if (!HollowKnightVoices.Active)
            {
                VoicesOff();
                return;
            }
            if (_turning && !_talking) FaceHero();
            HeroController hero = HeroController.SilentInstance;
            if (!Listens || hero == null || !IsNear(hero))
            {
                _prompt.Hide();
                return;
            }
            _prompt.Show(gameObject, transform.position + new Vector3(0f, PromptHeight, 0f));
            HeroActions actions = InputHandler.Instance != null ? InputHandler.Instance.inputActions : null;
            if (actions == null || GameManager.instance.isPaused || !(actions.up.WasPressed || actions.down.WasPressed)) return;
            StartTalk();
        }

        bool IsNear(HeroController hero)
        {
            Vector3 away = hero.transform.position - transform.position;
            return Mathf.Abs(away.x) <= TalkReach && Mathf.Abs(away.y) <= TalkHeight;
        }

        void FaceHero()
        {
            HeroController hero = HeroController.SilentInstance;
            if (hero == null) return;
            float facing = hero.transform.position.x < transform.position.x ? 1f : -1f;
            if (facing * transform.localScale.x > 0f) return;
            Run(Turn(facing));
        }

        IEnumerator Turn(float facing)
        {
            _turning = false;
            yield return PlayOnce(_animator.GetClipByName("Turn"));
            if (!_peaceful || HasFlower) yield break;
            Vector3 scale = transform.localScale;
            transform.localScale = new Vector3(facing * Mathf.Abs(scale.x), scale.y, scale.z);
            _animator.Play("Idle");
            _turning = true;
        }

        IEnumerator PlayOnce(tk2dSpriteAnimationClip clip)
        {
            if (clip == null) yield break;
            _animator.Play(clip);
            yield return new WaitForSeconds(Mathf.Min(clip.Duration, 2f));
        }

        void Run(IEnumerator steps) { StartCoroutine(VoiceTalk.Guarded(steps, Failed)); }

        // ── Talking ────────────────────────────────────────────────────────

        static string StartTalkNow(bool dream)
        {
            HeroController hero = HeroController.SilentInstance;
            if (_current == null || !_current.Listens) return "nobody to talk to";
            if (hero == null || !hero.CanTalk()) return "the hero cannot talk now";
            _current._talking = true;
            _current._prompt.Hide();
            _current.Run(dream ? _current.Dream() : _current._home ? _current.TalkAtHome() : _current.TalkBeaten());
            return null;
        }

        void StartTalk() { StartTalkNow(false); }

        void DreamHit()
        {
            if (!Listens || HeroController.SilentInstance == null) return;
            _talking = true;
            _prompt.Hide();
            Run(Dream());
        }

        IEnumerator Dream()
        {
            string key = _home ? VoiceLurker.DreamAtHome : HasFlower ? VoiceLurker.DreamWithFlower : VoiceLurker.DreamBefore;
            yield return _talk.BeginDream();
            yield return _talk.Say(key);
            yield return _talk.End();
            _talking = false;
        }

        IEnumerator TalkAtHome()
        {
            string key = VoiceLurker.NextIdle(id => VoiceSaveDataHost.Store.Get(id), Keep, ref _repeated);
            yield return _talk.Begin(transform, TalkDistance, -1);
            yield return _talk.Say(key);
            yield return _talk.End();
            _talking = false;
        }

        IEnumerator TalkBeaten()
        {
            yield return _talk.Begin(transform, TalkDistance, 0);
            if (HasFlower)
            {
                yield return _talk.Say(VoiceLurker.FlowerAgain);
                yield return _talk.End();
                _talking = false;
                yield break;
            }
            yield return _talk.Say(VoiceLurker.Beaten);
            bool yes = false;
            yield return _talk.Ask(VoiceLurker.Request, gameObject, answer => yes = answer);
            if (yes)
            {
                PlayerData pd = PlayerData.instance;
                string answer = VoiceLurker.AnswerTo(pd.hasXunFlower, pd.xunFlowerBroken);
                if (answer == VoiceLurker.Flower) yield return TakeFlower();
                else yield return new WaitForSeconds(2f);
                yield return _talk.OpenAgain();
                yield return _talk.Say(answer);
            }
            yield return _talk.End();
            _talking = false;
            if (!HasFlower) yield return Leave(yes ? 0f : 5f);
        }

        IEnumerator TakeFlower()
        {
            _turning = false;
            _animator.Play("Idle");
            yield return new WaitForSeconds(1f);
            SlashSound();
            yield return PlayOnce(_art.Snatch);
            // In one step, so that no save has the one without the other.
            PlayerData.instance.hasXunFlower = false;
            VoiceLurker.GiveFlower(Keep);
            EnemyDeathEffects.RecordKillForJournal("PaleLurker");
            DropKey();
            _animator.Play(_art.Idle);
            VoiceAchievements.Award(VoiceLurker.Achievement);
            yield return new WaitForSeconds(1f);
        }

        void SlashSound()
        {
            HeroController hero = HeroController.SilentInstance;
            var slash = hero != null && hero.normalSlash != null ? hero.normalSlash.GetComponent<AudioSource>() : null;
            var own = GetComponent<AudioSource>();
            if (slash != null && slash.clip != null && own != null) own.PlayOneShot(slash.clip, 0.7f);
        }

        // At the hero's feet, which he can reach for certain. The gates open when it is picked up. If he leaves it,
        // the body in the room has it on the next visit, as after a fight.
        void DropKey()
        {
            Transform key = FindKey(gameObject);
            Transform hero = HeroController.SilentInstance.transform;
            GameObject dropped = Instantiate(key.gameObject);
            dropped.transform.position = new Vector3(hero.position.x, hero.position.y, key.position.z);
            dropped.SetActive(true);
        }

        // ── Back to the fight, or away ─────────────────────────────────────

        void Fightable()
        {
            _peaceful = _turning = _settled = false;
            _prompt.Hide();
            foreach (Transform child in transform)
                if (child.GetComponent<VoiceLurkerDream>() != null) Destroy(child.gameObject);
            gameObject.layer = EnemyLayer;
            _collider.isTrigger = false;
            _body.gravityScale = Gravity;
            _health.enabled = true;
            if (_touch != null) _touch.damageDealt = _touchDamage;
        }

        void Fight(string state)
        {
            foreach (GameObject child in _hidden)
                if (child != null) child.SetActive(true);
            _hidden.Clear();
            _fight.enabled = true;
            _fight.SetState(state);
        }

        /// <summary>It can be killed until it has dug itself in; then its body and key are the game's as ever.</summary>
        IEnumerator Leave(float wait)
        {
            Fightable();
            _animator.Play("Idle");
            yield return new WaitForSeconds(wait);
            FsmState dormant = VoiceStep.Find(_fight, DormantState);
            foreach (FsmTransition next in VoiceStep.Find(_fight, DiggingState).Transitions)
            {
                next.ToState = DormantState;
                next.ToFsmState = dormant;
            }
            Fight(DigState);
            while (_fight.ActiveStateName != DiggingState) yield return null;
            while (_fight.ActiveStateName != DormantState) yield return null;
            PlayMakerFSM.BroadcastEvent(GatesOpen);
            gameObject.SetActive(false);
        }

        // The room must not stay locked by somebody who neither talks nor fights.
        void Failed()
        {
            _problem = "conversation broke off, see the log";
            _talk.Abort();
            _talking = false;
            if (!_home && !HasFlower && !_fight.enabled) FightOn();
        }

        void FightOn()
        {
            StopAllCoroutines();
            Fightable();
            Fight("Hop Antic");
        }

        /// <summary>Leaves the room as the game has it for these facts.</summary>
        void VoicesOff()
        {
            // One on its way out goes on; only that opens the gates.
            if (_peaceful) StopAllCoroutines();
            _talk.Abort();
            _talking = false;
            _prompt.Remove();
            if (_home)
            {
                if (_corpse != null) _corpse.SetActive(true);
                gameObject.SetActive(false);
            }
            else if (_peaceful && !HasFlower) FightOn();
            enabled = false;
        }

        void OnDestroy()
        {
            _talk.Abort();
            _prompt.Remove();
            if (_art != null) _art.Unload();
            if (ReferenceEquals(_current, this)) _current = null;
        }

        // ── Testing ────────────────────────────────────────────────────────

        public static string Command(string action)
        {
            PlayerData pd = PlayerData.instance;
            if (action == "") return "lurker " + Report;
            if (pd == null) return "error no save";
            switch (action)
            {
                case "talk":
                case "dream":
                {
                    string problem = StartTalkNow(action == "dream");
                    return problem == null ? "ok" : "error " + problem;
                }
                case "beat":
                {
                    GameObject lurker = GameObject.Find(RoomObject + "/" + EnemyName);
                    var health = lurker != null ? lurker.GetComponent<HealthManager>() : null;
                    if (health == null || !Spares(health)) return "error not spared, " + Report;
                    return "ok " + Report;
                }
                case "flower":
                case "broken":
                    pd.hasXunFlower = true;
                    pd.xunFlowerBroken = action == "broken";
                    return "ok " + Report;
                case "reset":
                    VoiceLurker.Forget(Keep);
                    return "ok " + Report;
                default:
                    return "error voice scene 49 [beat|talk|dream|flower|broken|reset]";
            }
        }
    }

    /// <summary>Tells when the Dream Nail hits the place it is on.</summary>
    internal sealed class VoiceLurkerDream : MonoBehaviour
    {
        public Action Hit;

        void OnTriggerEnter2D(Collider2D other)
        {
            if (other.CompareTag("Dream Attack") && Hit != null) Hit();
        }
    }
}
#endif
