// VoiceSettings — voices/settings.txt, which the launcher and the game both write.
//
// UTF-8, one "key=value" per line. Each side changes only its own lines and
// keeps the rest as it is, so a setting only the game knows survives a change
// made here. Read from the file every time: the game may have changed it.

package dev.silksong.launcher

import java.io.File
import java.io.IOException
import java.nio.file.Files
import java.nio.file.StandardCopyOption.ATOMIC_MOVE
import java.nio.file.StandardCopyOption.REPLACE_EXISTING

class VoiceSettings(private val file: File) {

    /** The voices' own volume. Missing or unreadable, it is the default. */
    val volume: Int
        get() = try {
            // The last line counts, as in every settings file the game reads.
            lines().lastOrNull { key(it) == VOLUME }
                ?.substringAfter('=')?.trim()?.toIntOrNull()
                ?.takeIf { it in 0..LOUDEST }
        } catch (e: IOException) {
            null
        } ?: LOUDEST

    /** Throws when it cannot be saved; the file is then as it was. */
    fun saveVolume(value: Int) {
        require(value in 0..LOUDEST)
        // A file that is there but cannot be read stops this: writing would lose its other lines.
        val lines = lines().toMutableList()
        val at = lines.indexOfFirst { key(it) == VOLUME }
        lines.removeAll { key(it) == VOLUME }
        lines.add(if (at < 0) lines.size else at, "$VOLUME=$value")

        file.parentFile?.mkdirs()
        // Not the name the game uses for its own temporary file: both may be writing.
        val part = File(file.path + ".launcher")
        try {
            part.writeText(lines.joinToString("\n", postfix = "\n"))
            Files.move(part.toPath(), file.toPath(), ATOMIC_MOVE, REPLACE_EXISTING)
        } finally {
            part.delete()
        }
    }

    private fun lines(): List<String> {
        if (!file.exists()) return emptyList()
        return file.readText().removePrefix("\uFEFF").removeSuffix("\n").let { if (it.isEmpty()) emptyList() else it.split('\n') }
    }

    private fun key(line: String): String? = if ('=' in line) line.substringBefore('=').trim() else null

    companion object {
        const val LOUDEST = 10
        private const val VOLUME = "volume"
    }
}
