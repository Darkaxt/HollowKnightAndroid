// LauncherActivity — the menu, and the app's entry point once the game has
// been built. GameActivity is a regular non-launchable Activity, invoked only
// via the Intent in launchGame().
//
// One panel: game cards, an account section (Steam or GOG sign-in + cloud
// saves), a Game section (Plugins, Skins, Settings, View logs), a one-line
// status and PLAY. The live LauncherLog is mirrored on the lower display
// (LowerDisplayLog). Sign-in state is persisted via TokenStore and GogAuth;
// see CloudAccount.

package dev.silksong.launcher

import android.app.Activity
import android.content.Intent
import android.os.Bundle
import android.view.View
import android.view.WindowManager
import android.widget.Button
import android.widget.LinearLayout
import android.widget.ProgressBar
import android.widget.TextView
import android.widget.Toast
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import dev.silksong.launcher.build.GenerationPublisher
import dev.silksong.launcher.build.UnityToolchainDescriptor
import dev.silksong.launcher.build.UnityToolchainRegistry
import dev.silksong.launcher.profiles.GameProfiles
import dev.silksong.launcher.profiles.GameProfile
import dev.silksong.launcher.profiles.LegacySilksongAdopter
import dev.silksong.launcher.profiles.ProfileBuildPaths
import dev.silksong.launcher.profiles.SelectedGameStore
import dev.silksong.launcher.runtime.EvidenceKind
import dev.silksong.launcher.runtime.GameLifecycleAuthority
import dev.silksong.launcher.runtime.GameProcessInspector
import dev.silksong.launcher.runtime.GameProcessState
import dev.silksong.launcher.runtime.LaunchEligibility
import dev.silksong.launcher.runtime.LaunchEligibilityCode
import dev.silksong.launcher.runtime.LauncherRuntimeProvider
import dev.silksong.launcher.runtime.RuntimeCondition
import dev.silksong.launcher.runtime.RuntimeRequest
import dev.silksong.launcher.runtime.RuntimeState
import dev.silksong.launcher.shortcuts.GameShortcutContract
import dev.silksong.launcher.shortcuts.GameShortcutController
import dev.silksong.launcher.shortcuts.GameShortcutResult
import dev.silksong.launcher.skins.ui.SkinsActivity

class LauncherActivity : Activity() {

    internal companion object {
        /** Set by setup only when the app was just opened from its icon. */
        const val EXTRA_AUTO_LAUNCH = "dev.silksong.launcher.extra.AUTO_LAUNCH"

        private const val REQ_LOGIN = 1
        private const val REQ_GOG_LOGIN = 2

        /** The last user-visible outcome (cloud transfer, launch problem), shown in the status line.
         *  Process-lived: the launcher process survives the game. */
        @Volatile var lastResult: String? = null
    }

    private val cloudSaves by lazy { CloudSaves(this, profile) }
    private val uiScope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)

    private val selectedGameStore by lazy { SelectedGameStore(this) }
    private val profile by lazy { selectedGameStore.get() }
    private val buildPaths by lazy {
        ProfileBuildPaths(
            filesDir,
            requireNotNull(getExternalFilesDir(null)) { "No external files directory" },
            profile,
        )
    }
    private val runtime by lazy { LauncherRuntimeProvider.from(this) }
    private val runtimeRequest by lazy { RuntimeRequest(this, profile, buildPaths) }
    private val shortcutController by lazy { GameShortcutController(this) }

    // Panels.
    private lateinit var launchPanel: LinearLayout
    private lateinit var runtimeBanner: TextView
    private lateinit var radioHollowKnight: GameCardView
    private lateinit var radioSilksong: GameCardView
    private lateinit var hollowKnightStatus: TextView
    private lateinit var silksongStatus: TextView

    // Launch-panel widgets.
    private lateinit var txtLoginStatus: TextView
    private lateinit var btnLogin: Button
    private lateinit var btnPull: Button
    private lateinit var btnPush: Button
    private lateinit var spinPull: ProgressBar
    private lateinit var spinPush: ProgressBar
    private lateinit var btnMods: Button
    private lateinit var btnSkins: Button
    private lateinit var btnSettings: Button
    private lateinit var btnLogs: Button
    private lateinit var btnLaunch: Button
    private lateinit var txtStatusLine: TextView
    private val lowerDisplay by lazy { LowerDisplayLog(this) { lowerDisplayHeader() } }

    /**
     * One player-class repair per visit to this screen. See
     * [repairPlayerClasses].
     */
    private var repairAttempted = false

    private lateinit var settings: SettingsStore
    private lateinit var selectedRuntimeState: RuntimeState

    /** Steam or GOG, whichever cloud saves sync with -- one at a time. See [CloudAccount]. */
    private var account: CloudAccount? = null

    // True between launchGame() and the next onResume. Drives the
    // auto-push trigger: only push when we just returned from the game
    // (so a casual "user opened the launcher to read the log" doesn't
    // fire a push).
    private var returningFromGame: Boolean = false

    // Reentrancy guard for cloud operations — manual + auto can both
    // schedule pulls/pushes and we don't want overlapping sessions on
    // the same Steam account.
    private var cloudJob: Job? = null
    private val achievements by lazy { AchievementRuns(this, profile, settings, uiScope, ::recordResult, ::signInLost) }

    private fun recordResult(result: String) {
        lastResult = result
        runOnUiThread { if (::txtStatusLine.isInitialized) refreshStatusLine() }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        PortInterruption.consumeInterrupted(this)?.let { game ->
            LauncherLog.log("port: the last port of $game was cut off before it finished")
            lastResult = "Port of $game was interrupted by Android · prepare again to resume"
        }
        VoiceImport.resume(this)
        val directLaunch = acceptDirectLaunch(intent)
        if (profile.id == "silksong") {
            val adoption = LegacySilksongAdopter.adopt(
                filesDir,
                requireNotNull(getExternalFilesDir(null)) { "No external files directory" },
                buildPaths,
            )
            if (adoption.moved.isNotEmpty()) {
                LauncherLog.log("adopted legacy Silksong state: ${adoption.moved.joinToString()}")
            }
            if (adoption.conflicts.isNotEmpty()) {
                LauncherLog.log("legacy Silksong state kept beside existing profile state: ${adoption.conflicts.joinToString()}")
            }
        }
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        setContentView(R.layout.activity_launcher)

        launchPanel = findViewById(R.id.launch_panel)
        runtimeBanner = findViewById(R.id.txt_runtime_banner)
        radioHollowKnight = findViewById(R.id.radio_hollow_knight)
        radioSilksong = findViewById(R.id.radio_silksong)
        hollowKnightStatus = findViewById(R.id.txt_hollow_knight_status)
        silksongStatus = findViewById(R.id.txt_silksong_status)
        txtLoginStatus = findViewById(R.id.txt_login_status)
        btnLogin = findViewById(R.id.btn_login)
        btnPull = findViewById(R.id.btn_pull)
        btnPush = findViewById(R.id.btn_push)
        spinPull = findViewById(R.id.spin_pull)
        spinPush = findViewById(R.id.spin_push)
        btnMods = findViewById(R.id.btn_mods)
        btnSkins = findViewById(R.id.btn_skins)
        btnSettings = findViewById(R.id.btn_settings)
        btnLogs = findViewById(R.id.btn_logs)
        btnLaunch = findViewById(R.id.btn_launch)
        txtStatusLine = findViewById(R.id.txt_status_line)

        bindProfileControls()
        settings = SettingsStore(this, profile)
        account = CloudAccount.current(this)
        refreshLoginUi()
        LauncherLog.log("Launcher ready. Signed in: ${account?.label ?: "no"}")

        // Attach click listeners up front — independent of which panel
        // is visible. setOnClickListener registers on the View object
        // itself; visibility transitions don't unregister anything.
        // Doing it here (vs deferring into showLaunchPanel's post()) is
        // important because the Ayn Thor's built-in gamepad input puts
        // Android into "non-touch focus mode": tap-1 just moves focus,
        // tap-2 fires the click — which was the actual two-press bug.
        // Setting listeners early + NEVER calling requestFocus() keeps
        // the activity in touch mode where tap = click.
        btnLogin.setOnClickListener { onLoginClicked() }
        btnPull.setOnClickListener { onPullClicked() }
        btnPush.setOnClickListener { onPushClicked() }
        btnMods.setOnClickListener {
            startActivity(Intent(this, ModsActivity::class.java))
        }
        btnSkins.setOnClickListener {
            startActivity(Intent(this, SkinsActivity::class.java))
        }
        btnSettings.setOnClickListener { onSettingsClicked() }
        btnLogs.setOnClickListener {
            startActivity(Intent(this, LogActivity::class.java))
        }
        // Pinning is a long-press on the card, off the card face.
        radioHollowKnight.setOnLongClickListener {
            onShortcutClicked(GameProfiles.require("hollow-knight"))
            true
        }
        radioSilksong.setOnLongClickListener {
            onShortcutClicked(GameProfiles.require("silksong"))
            true
        }
        btnLaunch.setOnClickListener { onLaunchClicked() }

        showLaunchPanel()
        if (directLaunch) {
            intent.action = null
            btnLaunch.post { onLaunchClicked() }
        }

        // Only a genuine app open: setup forwarding the icon tap (or the icon
        // landing here directly). Not a recreation behind the game, and not a
        // hand-off after a build or a "Play" tap on the setup screen.
        val opened = intent?.getBooleanExtra(EXTRA_AUTO_LAUNCH, false) == true ||
            intent?.action == Intent.ACTION_MAIN
        if (savedInstanceState == null && !directLaunch && opened && settings.autoLaunch) {
            LauncherLog.log("Auto-launch: starting the game")
            btnLaunch.post { onLaunchClicked() }
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        val requested = directLaunchProfile(intent) ?: return
        selectedGameStore.set(requested)
        setIntent(intent)
        if (requested.id != profile.id) {
            recreate()
        } else {
            intent.action = null
            btnLaunch.post { onLaunchClicked() }
        }
    }

    override fun onPause() {
        lowerDisplay.hide()
        super.onPause()
    }

    override fun onDestroy() {
        lowerDisplay.hide()
        uiScope.cancel()
        super.onDestroy()
    }

    // ── State transitions ──────────────────────────────────────────────

    private fun showLaunchPanel() {
        launchPanel.visibility = View.VISIBLE
    }

    private fun bindProfileControls() {
        val hollowKnight = GameProfiles.require("hollow-knight")
        val silksong = GameProfiles.require("silksong")
        radioHollowKnight.setOnClickListener { selectProfile(hollowKnight) }
        radioSilksong.setOnClickListener { selectProfile(silksong) }
        runtimeBanner.visibility =
            if (runtime.evidenceKind == EvidenceKind.EMULATOR_FAKE) View.VISIBLE else View.GONE
        refreshProfileCards()
    }

    private fun refreshProfileCards() {
        val hollowKnight = GameProfiles.require("hollow-knight")
        val silksong = GameProfiles.require("silksong")
        val hollowKnightState = inspect(hollowKnight)
        val silksongState = inspect(silksong)
        selectedRuntimeState = if (profile.id == hollowKnight.id) hollowKnightState else silksongState

        radioHollowKnight.isChecked = profile.id == hollowKnight.id
        radioSilksong.isChecked = profile.id == silksong.id
        bindCard(radioHollowKnight, hollowKnightStatus, hollowKnight, hollowKnightState)
        bindCard(radioSilksong, silksongStatus, silksong, silksongState)
        lowerDisplay.refreshHeader()
        btnLaunch.text = if (selectedRuntimeState.ready) {
            getString(R.string.action_play_game, profile.displayName)
        } else {
            getString(R.string.action_prepare_game, profile.displayName)
        }
    }

    private fun inspect(target: GameProfile): RuntimeState {
        val paths = if (target.id == profile.id) {
            buildPaths
        } else {
            ProfileBuildPaths(
                filesDir,
                requireNotNull(getExternalFilesDir(null)) { "No external files directory" },
                target,
            )
        }
        return runCatching { runtime.inspect(RuntimeRequest(this, target, paths)) }
            .getOrElse {
                RuntimeState(
                    ready = false,
                    generationId = null,
                    detail = it.message ?: "inspection failed",
                    condition = RuntimeCondition.NEEDS_REPAIR,
                )
            }
    }

    /** Card status says what the game needs; "Pinned" marks a home-screen shortcut. */
    private fun bindCard(card: GameCardView, status: TextView, target: GameProfile, state: RuntimeState) {
        val label = getString(cardLabel(state))
        status.text = if (state.ready && shortcutController.isPinned(target)) {
            getString(R.string.card_pinned_suffix, label)
        } else {
            label
        }
        card.contentDescription = getString(R.string.card_long_press_hint, target.displayName, label)
    }

    private fun cardLabel(state: RuntimeState): Int = when (state.condition) {
        RuntimeCondition.READY -> R.string.card_ready
        RuntimeCondition.BUILDING -> R.string.card_porting
        RuntimeCondition.NEEDS_REPAIR -> R.string.card_update_needed
        RuntimeCondition.NOT_CONFIGURED -> R.string.card_not_ported
    }

    private fun lowerDisplayHeader(): String {
        val state = if (::selectedRuntimeState.isInitialized) getString(cardLabel(selectedRuntimeState)) else ""
        return listOf(profile.displayName, state).filter(String::isNotEmpty).joinToString(" · ")
    }

    private fun versionName(): String = runCatching {
        packageManager.getPackageInfo(packageName, 0).versionName
    }.getOrNull().orEmpty()

    private fun refreshStatusLine() {
        val cloud = when {
            account == null -> getString(R.string.home_cloud_off)
            settings.autoPull || settings.autoPush -> getString(
                R.string.home_cloud_on,
                listOfNotNull(
                    "download".takeIf { settings.autoPull },
                    "upload".takeIf { settings.autoPush },
                ).joinToString(" + "),
            )
            else -> getString(R.string.home_cloud_manual)
        }
        val parts = mutableListOf(cloud)
        lastResult?.let { parts += getString(R.string.home_last_result, it) }
        txtStatusLine.text = getString(R.string.home_status_line, versionName(), parts.joinToString(" · "))
    }

    private fun selectProfile(selected: GameProfile) {
        if (selected.id == profile.id) return
        selectedGameStore.set(selected)
        recreate()
    }

    private fun shortcutName(target: GameProfile): String = when (target.id) {
        "silksong" -> "Silksong"
        else -> target.displayName
    }

    private fun directLaunchProfile(source: Intent): GameProfile? {
        if (source.action != GameShortcutContract.ACTION_DIRECT_LAUNCH) return null
        val id = source.getStringExtra(GameShortcutContract.PROFILE_ID_EXTRA)
        val requested = id?.let(GameProfiles::find)
        if (requested == null) {
            LauncherLog.log("Ignored direct-launch shortcut with unsupported profile: $id")
        }
        return requested
    }

    private fun acceptDirectLaunch(source: Intent): Boolean {
        val requested = directLaunchProfile(source) ?: return false
        selectedGameStore.set(requested)
        return true
    }

    private fun onShortcutClicked(target: GameProfile) {
        val result = shortcutController.request(target, inspect(target))
        val message = when (result) {
            GameShortcutResult.REQUESTED -> getString(R.string.shortcut_requested, shortcutName(target))
            GameShortcutResult.ALREADY_PINNED -> getString(R.string.shortcut_already_exists, shortcutName(target))
            GameShortcutResult.UNSUPPORTED -> getString(R.string.shortcut_unsupported)
            GameShortcutResult.NOT_READY -> getString(R.string.shortcut_not_ready, target.displayName)
            GameShortcutResult.REJECTED -> getString(R.string.shortcut_rejected)
        }
        LauncherLog.log(message)
        Toast.makeText(this, message, Toast.LENGTH_SHORT).show()
    }

    override fun onResume() {
        super.onResume()
        // Launch ownership belongs to the launcher process, not this Activity instance or profile.
        GameLifecycleAuthority.clearProcessLaunchPending()
        if (::radioHollowKnight.isInitialized) {
            refreshProfileCards()
            refreshStatusLine()
            lowerDisplay.show()
        }
        // A sign-in can change on another screen -- setup's GOG download
        // signs in to GOG, and with it out of Steam.
        account = CloudAccount.current(this)
        refreshLoginUi()
        // Auto-push fires after the user returns from playing the
        // game. We use a flag (set in launchGame) instead of just
        // "always on resume" so dismissing dialogs / opening
        // Settings + coming back doesn't trigger a push.
        val played = returningFromGame
        if (played) {
            returningFromGame = false
            maybeAutoPush()
        }
        achievements.whenDue(account, played, cloudJob)
    }

    // ── Login ──────────────────────────────────────────────────────────

    /**
     * One button for the account: "Sign in" asks which, and "Signed into
     * Steam" / "Signed into GOG" offers to sign out. There is no switching
     * straight from one to the other -- signing out and picking the other is
     * the way, and says plainly that the first is gone.
     */
    private fun onLoginClicked() {
        val current = account
        if (current != null) {
            confirmSignOut(current)
            return
        }
        android.app.AlertDialog.Builder(this)
            .setTitle(R.string.sign_in_pick_title)
            .setItems(arrayOf("Steam", "GOG")) { _, which ->
                val activity = if (which == 0) LoginActivity::class.java else GogLoginActivity::class.java
                @Suppress("DEPRECATION")
                startActivityForResult(Intent(this, activity), if (which == 0) REQ_LOGIN else REQ_GOG_LOGIN)
            }
            .setNegativeButton(android.R.string.cancel, null)
            .show()
    }

    private fun confirmSignOut(current: CloudAccount) {
        android.app.AlertDialog.Builder(this)
            .setTitle(getString(R.string.sign_out_title, current.label))
            .setMessage(R.string.sign_out_message)
            .setPositiveButton(R.string.sign_out_confirm) { _, _ ->
                CloudAccount.signOut(this, current)
                account = null
                refreshLoginUi()
            }
            .setNegativeButton(android.R.string.cancel, null)
            .show()
    }

    @Deprecated("Use the Activity Result APIs — fine for Phase 1 scaffolding")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        super.onActivityResult(requestCode, resultCode, data)
        if (requestCode == REQ_GOG_LOGIN) {
            onGogLogin(resultCode, data)
            return
        }
        if (requestCode != REQ_LOGIN) return
        if (resultCode != RESULT_OK || data == null) {
            LauncherLog.log("Login cancelled")
            return
        }
        val accountName = data.getStringExtra(LoginActivity.EXTRA_ACCOUNT)
        val token = data.getStringExtra(LoginActivity.EXTRA_TOKEN)
        if (accountName.isNullOrEmpty() || token.isNullOrEmpty()) {
            LauncherLog.log("Login returned without account/token")
            return
        }
        val newCreds = TokenStore.Credentials(accountName, token)
        CloudAccount.signedInToSteam(this, newCreds)
        account = CloudAccount.Steam(newCreds)
        refreshLoginUi()
    }

    private fun onGogLogin(resultCode: Int, data: Intent?) {
        val code = data?.getStringExtra(GogLoginActivity.EXTRA_CODE)
        if (resultCode != RESULT_OK || code.isNullOrEmpty()) {
            LauncherLog.log("GOG sign-in cancelled")
            return
        }
        btnLogin.isEnabled = false
        uiScope.launch {
            try {
                GogAuth.authenticateWithCode(this@LauncherActivity, code)
                CloudAccount.signedInToGog(this@LauncherActivity)
                account = CloudAccount.current(this@LauncherActivity)
            } catch (t: Throwable) {
                LauncherLog.log("GOG sign-in failed: ${t.message ?: t.javaClass.simpleName}")
            } finally {
                btnLogin.isEnabled = cloudJob?.isActive != true
                refreshLoginUi()
            }
        }
    }

    private fun refreshLoginUi() {
        val a = account
        // One account for both games, which each have their own saves in it.
        if (a == null) {
            txtLoginStatus.text = getString(R.string.home_steam_signed_out)
            btnLogin.text = getString(R.string.action_sign_in)
            btnPull.isEnabled = false
            btnPush.isEnabled = false
        } else {
            // The button names the service only. The Steam account name the
            // line above has always shown stays there; GOG's sign-in carries
            // no name to show.
            txtLoginStatus.text =
                (a as? CloudAccount.Steam)?.let { getString(R.string.home_steam_signed_in, it.credentials.accountName) }
                    ?: getString(R.string.home_gog_signed_in)
            btnLogin.text = getString(R.string.action_signed_into, a.label)
            btnPull.isEnabled = cloudJob?.isActive != true
            btnPush.isEnabled = cloudJob?.isActive != true
        }
        if (::txtStatusLine.isInitialized) refreshStatusLine()
    }

    // ── Cloud save: pull (Phase 1c) ────────────────────────────────────

    private fun onPullClicked() {
        val c = account
        if (c == null) {
            LauncherLog.log("Pull: not logged in")
            return
        }
        runCloudJob(spinPull, btnPull, R.string.action_pull_saves_busy) { pullFlow(c, manual = true) }
    }

    /**
     * Brings newer cloud saves down; see [SaveSync] for what may be replaced
     * without a question. Returns false only when the player left a question
     * about a conflict open, which keeps the game from starting. A cloud that
     * cannot be reached does not: the game starts on the saves on the device.
     */
    private suspend fun pullFlow(c: CloudAccount, manual: Boolean): Boolean {
        try {
            val result = cloudSaves.download(c, manual)
            recordResult(cloudSaves.describe(result))
            return !result.cancelled
        } catch (t: Throwable) {
            if (t is CancellationException) throw t
            LauncherLog.log("Cloud download failed: ${t.message ?: t.javaClass.simpleName}")
            recordResult(getString(R.string.cloud_result_download_failed))
            android.util.Log.e("SilksongLauncher.Cloud", "download failed", t)
            signInLost(c, t)
            return true
        }
    }

    // ── Cloud save: push (Phase 1d) ────────────────────────────────────

    private fun onPushClicked() {
        val c = account
        if (c == null) {
            LauncherLog.log("Push: not logged in")
            return
        }
        runCloudJob(spinPush, btnPush, R.string.action_push_saves_busy) { pushFlow(c, manual = true) }
    }

    /**
     * Settings → auto-push, triggered from [onResume] when we just
     * came back from the game. Unlike the button it leaves saves alone
     * that tools were used in, and the status line says so.
     */
    private fun maybeAutoPush() {
        val c = account ?: return
        if (!settings.autoPush) return
        LauncherLog.log("Auto-push: starting (returned from game, settings enabled)")
        runCloudJob(spinPush, btnPush, R.string.action_push_saves_busy) { pushFlow(c, manual = false) }
    }

    private suspend fun pushFlow(c: CloudAccount, manual: Boolean) {
        try {
            recordResult(cloudSaves.describe(cloudSaves.upload(c, manual)))
        } catch (t: Throwable) {
            if (t is CancellationException) throw t
            LauncherLog.log("Cloud upload failed: ${t.message ?: t.javaClass.simpleName}")
            recordResult(getString(R.string.cloud_result_upload_failed))
            android.util.Log.e("SilksongLauncher.Cloud", "upload failed", t)
            signInLost(c, t)
        }
    }

    /**
     * When a cloud operation failed because the sign-in itself is gone --
     * Steam or GOG no longer takes the saved token -- says so, and signs out.
     *
     * Kept otherwise, a dead sign-in leaves the button reading "Signed into
     * Steam" while every sync fails the same way, with the reason only in the
     * log. Playing is never held up by it: a pre-launch pull that ends here
     * still starts the game, on the saves already on the device.
     */
    private fun signInLost(failed: CloudAccount, t: Throwable) {
        if (!CloudAccount.isSignInLost(t)) return
        // Only if it is still the account that failed: a sign-in made in the
        // meantime is not the one that expired.
        if (account != failed) return
        CloudAccount.signOut(this, failed)
        account = null
        refreshLoginUi()
        if (isFinishing || isDestroyed) return
        android.app.AlertDialog.Builder(this)
            .setTitle(getString(R.string.sign_in_expired_title, failed.label))
            .setMessage(getString(R.string.sign_in_expired_message, failed.label))
            .setPositiveButton(android.R.string.ok, null)
            .show()
    }

    // ── Settings ───────────────────────────────────────────────────────

    private fun onSettingsClicked() {
        startActivity(Intent(this, SettingsActivity::class.java))
    }

    // ── Cloud-job scheduling ───────────────────────────────────────────

    /**
     * Schedules [block] as the sole in-flight cloud job. If one is
     * already running we no-op (and log) — overlapping logins on the
     * same Steam account either race for the same CM session or
     * trip Steam's "another client signed in" guard. We also
     * disable the action buttons (Pull, Push, AND Launch) while a
     * job runs so the UI matches the underlying state — in
     * particular, auto-pull at startup needs to finish before the
     * user can launch the game, or the player gets dropped into a
     * still-stale local save.
     */
    /**
     * Runs one cloud operation, with the arrow on its button replaced by a
     * spinner for the duration.
     *
     * Both operations funnel through here, so the spinner has to be told which
     * button it belongs to. The label stays put and only the arrow is swapped:
     * a button whose text changes to "Downloading..." moves its own edges
     * about, and the pair is sized to sit on one row.
     */
    private fun runCloudJob(
        spinner: ProgressBar? = null,
        button: Button? = null,
        busyLabel: Int = 0,
        block: suspend () -> Unit,
    ) {
        if (cloudJob?.isActive == true) {
            LauncherLog.log("Cloud op already running — skipping")
            return
        }
        btnPull.isEnabled = false
        btnPush.isEnabled = false
        btnLaunch.isEnabled = false
        // The transfer belongs to the account it started with.
        btnLogin.isEnabled = false
        spinner?.visibility = View.VISIBLE
        if (busyLabel != 0) button?.text = getString(busyLabel)
        cloudJob = uiScope.launch {
            try {
                achievements.stop()
                block()
            } finally {
                spinner?.visibility = View.GONE
                // Both, unconditionally: cheaper than remembering which one
                // was changed, and correct if a future caller changes both.
                btnPull.text = getString(R.string.action_pull_saves)
                btnPush.text = getString(R.string.action_push_saves)
                btnLaunch.isEnabled = true
                btnLogin.isEnabled = true
                if (account != null) {
                    btnPull.isEnabled = true
                    btnPush.isEnabled = true
                }
            }
        }
    }

    // ── Launch the game ────────────────────────────────────────────────

    private fun onLaunchClicked() {
        if (!ensureLaunchEligible()) return
        // Before anything else, because it is the one thing here that changes
        // what the player is about to run rather than what it will read.
        if (modsNeedBuilding()) {
            askAboutMods()
            return
        }
        continueLaunch()
    }

    private fun launchBlocked(title: String, message: String) {
        LauncherLog.log("Launch blocked: $message")
        recordResult(title)
        android.app.AlertDialog.Builder(this)
            .setTitle(title)
            .setMessage(message)
            .setPositiveButton(android.R.string.ok, null)
            .show()
    }

    /**
     * Whether the mods folder has moved on from the build that exists.
     *
     * Only the folder's contents, never the switches: turning a mod on or off
     * is applied at startup by the gate the weaver wove around it, so it is
     * already true of the build sitting on disk. Asking about that would be
     * offering a twenty-minute rebuild for something that has already
     * happened.
     */
    private fun modsNeedBuilding(): Boolean = try {
        val mods = Mods.dir(this)
        val published = GenerationPublisher(buildPaths.profilePaths).current()
        if (published == null) {
            false
        } else {
            val metadata = runCatching { Mods.publishedMetadataRoot(published) }.getOrNull()
            metadata?.let { Mods.isStale(mods, it, assets) } ?: true
        }
    } catch (t: Throwable) {
        // Unknown published mod status needs a rebuild. Gate preparation
        // revalidates the metadata and aborts launch if it is still unusable.
        LauncherLog.log("Could not check the current generation's mod status: $t")
        true
    }

    /**
     * The offer, not the decision.
     *
     * "No" launches: a build is twenty minutes and somebody who has just sat
     * down to play has every right to leave a newly dropped mod until later.
     * The mod is simply not in the game until they say yes, which is what the
     * dialog says rather than implies.
     */
    private fun askAboutMods() {
        val mods = Mods.dir(this)
        val found = try { Mods.all(mods).size } catch (t: Throwable) { 0 }
        val what = if (found == 1) "A mod has" else "Mods have"
        android.app.AlertDialog.Builder(this)
            .setTitle("New mods detected")
            .setMessage(
                "$what been added, replaced or removed since the game was last built.\n\n" +
                    "Mods are compiled into the game, so applying the change means rebuilding. " +
                    "That takes several minutes — less than the first build, because only what " +
                    "actually changed is compiled again.\n\n" +
                    "Rebuild now, or play the build you already have?",
            )
            .setPositiveButton("Rebuild") { _, _ ->
                startActivity(
                    Intent(this, SetupActivity::class.java)
                        .putExtra(SetupActivity.EXTRA_REBUILD, true),
                )
                finish()
            }
            .setNegativeButton("Play anyway") { _, _ -> continueLaunch() }
            .setCancelable(true)
            .show()
    }

    /**
     * Launch button handler. Steam-style: if auto-pull is on and we're
     * logged in, sync the latest cloud saves DOWN first (resolving any
     * conflict via the dialog), then launch — so the player always
     * starts on the freshest save. Cancelling the conflict aborts the
     * launch. With auto-pull off or not logged in, we launch straight
     * away, and an upload after that session asks first.
     *
     * Every way to start the game comes through here: the button, a
     * shortcut, the automatic start and "Play anyway".
     */
    private fun continueLaunch() {
        if (cloudJob?.isActive == true || cloudSaves.isBusy) {
            launchBlocked(getString(R.string.cloud_busy_title), getString(R.string.cloud_busy_message))
            return
        }
        val c = account
        if (c == null || !settings.autoPull) {
            if (c != null) cloudSaves.startsUnchecked(c)
            launchGame()
            return
        }
        runCloudJob(spinPull, btnPull, R.string.action_pull_saves_busy) {
            LauncherLog.log("Looking for newer cloud saves before the start…")
            if (pullFlow(c, manual = false)) {
                launchGame()
            } else {
                LauncherLog.log("Launch aborted — unresolved save conflict")
            }
        }
    }

    private fun launchGame() {
        // The content is not part of the build: it is the depot's own bundle
        // tree, read through <files>/aa every time the game runs, and the
        // catalog can point nowhere else. So a depot that has been deleted or
        // moved is checked for here rather than being discovered by the engine
        // as an empty world, and the link is remade in case it moved.
        if (runtime.evidenceKind == EvidenceKind.ARM64_DEVICE) {
            val depot = DepotLocation.resolve(this, buildPaths)?.takeIf { PlayerImage.depotData(it) != null }
            if (depot == null) {
                LauncherLog.log("Launch aborted: the game's files are not on this device")
                missingGameFiles()
                return
            }
            runCatching { DepotLocation.relink(buildPaths, depot) }
                .onFailure { LauncherLog.log("could not relink the content", it) }
        }
        // A current generation also binds one exact Unity toolchain. Probe the
        // corresponding dex artifact before starting the cold game process so
        // a broken optimized/player dex can be repaired while diagnostics and
        // UI are still available.
        val descriptor = GenerationPublisher(buildPaths.profilePaths).current()
            ?.let { UnityToolchainRegistry.forContentHash(it.toolchainId) }
            ?: runCatching { UnityFetcher.descriptorFor(profile, DepotLocation.resolve(this, buildPaths)) }
                .getOrElse { UnityToolchainRegistry.resolve(profile) }
        val unityRoot = UnityToolchainRegistry.rootFor(filesDir, descriptor)
        if (!UnityDex.playerClassesUsable(this, descriptor, unityRoot)) {
            repairPlayerClasses(descriptor, unityRoot)
            return
        }
        startGameActivity()
    }

    /** Starts the game after launch authority and player-dex checks. */
    private fun startGameActivity() {
        // Also covers returns from asynchronous cloud sync and dex repair.
        if (!ensureLaunchEligible()) return
        if (cloudSaves.isBusy) {
            launchBlocked(getString(R.string.cloud_busy_title), getString(R.string.cloud_busy_message))
            return
        }
        val lifecycleAuthority = GameLifecycleAuthority.forModStateRoot(buildPaths.modStateRoot)
        var launchPending = false
        try {
            val intent = runtime.gameIntent(runtimeRequest)
            LauncherLog.log("Launching ${intent.component?.className} for ${profile.id}")
            // No FLAG_ACTIVITY_NEW_TASK / CLEAR_TASK and no finish()
            // here — we want Unity's activity ON TOP of ours in the
            // same task so the system back stack returns to us on
            // exit. Our `:launcher` process keeps us alive even
            // when Unity calls System.exit(0) on quit, so the
            // returning activity transition is just an OS-driven
            // resume of the still-living launcher.
            // Written here rather than when the user changes a setting: this
            // is the moment the game will read them, so it is the moment they
            // cannot be stale.
            settings.exportForGame(this)
            // Same reason, and the more important one: this is the last moment
            // before the engine owns the save directory. See SaveDir -- the
            // game promotes a stranded save temp over the real save without
            // saying so, and clearing them is only possible from out here.
            SaveDir.prepare(this, profile)
            achievements.prepareGame(account)
            val mods = Mods.dir(this)
            Mods.ensure(mods, buildPaths.modStateRoot)
            // Last mutable launch input, resolved and verified from the current
            // generation pointer inside this call. Failure aborts launch rather
            // than carrying stale gates into another profile or generation.
            Mods.writeCurrentGates(
                buildPaths.modStateRoot,
                GenerationPublisher(buildPaths.profilePaths),
            )
            lifecycleAuthority.markLaunchPending()
            launchPending = true
            returningFromGame = true
            startActivity(intent)
        } catch (t: Throwable) {
            if (launchPending) {
                runCatching { lifecycleAuthority.markLaunchCancelled() }
                    .onFailure { LauncherLog.log("Could not cancel pending game launch", it) }
                returningFromGame = false
            }
            LauncherLog.log("Failed to launch game: ${t.message}")
            recordResult("the game could not be started")
        }
    }

    /**
     * The installed game is incomplete or out of date for this app: resume
     * the build, or choose new game files first.
     *
     * "Change game files" is here as well as on the setup screen, because
     * "Resume build" starts the port at once and that screen hides its own
     * button while one runs. An app update is what usually brings this
     * prompt up, and new game files often arrive at the same time.
     */
    private fun askToRebuild() {
        LauncherLog.log("Launch held: the game installation is incomplete or out of date")
        // An install that reads its game from a folder the user chose is
        // copied into the app on this rebuild, and that needs room it may
        // not have. Said here, where the rebuild is agreed to.
        val copying = runCatching {
            DepotLocation.resolve(this, buildPaths)?.let { DepotCopy.isNeeded(this, profile, it) } == true
        }.getOrDefault(false)
        android.app.AlertDialog.Builder(this)
            .setTitle("The game needs rebuilding")
            .setMessage(
                "A previous build did not finish, or the installed game needs updating for this app.\n\n" +
                    "Resume the build before playing. Completed conversion and compilation work " +
                    "will be reused, and your game files and saves are kept." +
                    if (copying) {
                        "\n\nThis rebuild also copies the game's files into the app, which needs " +
                            "room for a second copy of them. The folder you chose is not changed, and " +
                            "afterwards you can delete it."
                    } else "",
            )
            .setPositiveButton("Resume build") { _, _ ->
                startActivity(
                    Intent(this, SetupActivity::class.java)
                        .putExtra(SetupActivity.EXTRA_REBUILD, true),
                )
                finish()
            }
            .setNeutralButton("Change game files") { _, _ ->
                startActivity(
                    Intent(this, SetupActivity::class.java)
                        .putExtra(SetupActivity.EXTRA_CHOOSE_SOURCE, true),
                )
                finish()
            }
            .setNegativeButton("Not now", null)
            .show()
    }

    private fun ensureLaunchEligible(): Boolean {
        val state = runtime.inspect(runtimeRequest)
        val processState = if (state.ready) {
            GameProcessInspector.inspect(this, runtime.gameProcessName(runtimeRequest))
        } else {
            GameProcessState.INACTIVE
        }
        return when (LaunchEligibility.evaluate(state, processState).code) {
            LaunchEligibilityCode.NOT_READY -> {
                btnLaunch.text = getString(R.string.action_prepare_game, profile.displayName)
                if (state.generationId != null) askToRebuild() else startActivity(Intent(this, SetupActivity::class.java))
                false
            }
            LaunchEligibilityCode.GAME_PROCESS_ACTIVE -> {
                launchBlocked(
                    getString(R.string.game_process_active_title),
                    getString(R.string.game_process_active_message),
                )
                false
            }
            LaunchEligibilityCode.GAME_PROCESS_STATE_UNKNOWN -> {
                launchBlocked(
                    getString(R.string.game_process_unknown_title),
                    getString(R.string.game_process_unknown_message),
                )
                false
            }
            LaunchEligibilityCode.READY -> true
        }
    }

    /**
     * Rebuilds the player classes, then launches -- or says why it cannot.
     *
     * A second or two, off the main thread because it dexes, with the launch
     * button held so it cannot be pressed into a second attempt on top of
     * this one. Silent when it works: this is a repair the user did not ask
     * for and does not need to know the details of, and the log has them.
     */
    private fun repairPlayerClasses(
        descriptor: UnityToolchainDescriptor,
        unityRoot: java.io.File,
    ) {
        if (repairAttempted) {
            // Once per visit to this screen. Dexing the same jar a third time
            // will not help, and a repair allowed to retry itself is a loop
            // waiting for a reason to happen.
            playerClassesBroken("The player classes could not be made loadable.")
            return
        }
        repairAttempted = true
        LauncherLog.log("Launch held: the player classes are not loadable")
        btnLaunch.isEnabled = false
        uiScope.launch {
            val problem = withContext(Dispatchers.IO) {
                UnityDex.repair(this@LauncherActivity, descriptor, unityRoot)
            }
            btnLaunch.isEnabled = true
            if (problem == null) {
                // Straight to the start, NOT back through launchGame: see
                // startGameActivity for why re-checking here loops.
                startGameActivity()
            } else {
                playerClassesBroken(problem)
            }
        }
    }

    /**
     * The game cannot be started and rebuilding its classes did not help.
     *
     * A dialog rather than a log line for the same reason as
     * [missingGameFiles]: from the outside this is the app declining to open
     * the game with no explanation. Offering the reset is offering the thing
     * that used to be the only known cure -- and saying what it costs, since
     * the depot and the saves are not part of it.
     */
    private fun playerClassesBroken(problem: String) {
        android.app.AlertDialog.Builder(this)
            .setTitle("The game cannot be started")
            .setMessage(
                "$problem\n\n" +
                    "The engine's Java classes are built on this device, and the game " +
                    "cannot open without them. Resetting the build will make them again. " +
                    "The game's files and your saves are not affected.",
            )
            .setPositiveButton("Reset the build") { _, _ ->
                startActivity(
                    Intent(this, SetupActivity::class.java)
                        .putExtra(SetupActivity.EXTRA_RESET, true),
                )
                finish()
            }
            .setNegativeButton("Not now", null)
            .show()
    }

    /**
     * The depot has gone since the game was built.
     *
     * Worth a dialog rather than a log line, because from the outside this
     * looks like the app breaking on its own. The content is not part of the
     * build -- it is several gigabytes, read from the app's own storage or, on
     * an install from before the game was copied there, from the folder the
     * user chose -- so losing it takes the game with it, and nothing about the
     * built engine says so.
     *
     * Nothing else is lost, and saying that matters: the toolchain, the engine
     * and the compiled objects are all still there, so supplying the files
     * again costs a rebuild and not the downloads of the first run.
     */
    private fun missingGameFiles() {
        android.app.AlertDialog.Builder(this)
            .setTitle("The game's files are missing")
            .setMessage(
                "${profile.displayName} reads its content from the game's files every time it " +
                    "starts, and they are no longer on this device, so the game cannot start.\n\n" +
                    "Download them from Steam again, or choose a folder with them. The tools " +
                    "and the engine are still here, so this will not take as long as the " +
                    "first time.",
            )
            .setPositiveButton("Find the files") { _, _ ->
                startActivity(Intent(this, SetupActivity::class.java))
                finish()
            }
            .setNegativeButton("Not now", null)
            .show()
    }
}
