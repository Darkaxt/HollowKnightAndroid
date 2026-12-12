package dev.silksong.launcher.runtime

import android.content.Context
import java.security.MessageDigest

object ProductionBuildSignature {
    fun compute(context: Context): String {
        return "1|" + computeSha256(context).take(16)
    }

    /**
     * The build marker for a game built with Unity [engineVersion]. The engine
     * is downloaded on the device rather than shipped among the assets, but a
     * game built against one engine cannot run on another, so a change of
     * engine (the game's files moving to another Unity version) must count as
     * a different build.
     */
    fun compute(context: Context, engineVersion: String): String =
        compute(context) + "|" + engineVersion

    fun computeSha256(context: Context): String {
        val digest = MessageDigest.getInstance("SHA-256")
        fun walk(path: String) {
            val names = runCatching { context.assets.list(path) }.getOrNull().orEmpty().sorted()
            if (names.isEmpty()) {
                runCatching { context.assets.open(path).use { digest.update(it.readBytes()) } }
                return
            }
            for (name in names) walk("$path/$name")
        }
        walk("ondevice")
        return digest.digest().joinToString("") { "%02x".format(it) }
    }
}
