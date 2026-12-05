package dev.froglet.haptics

import android.content.Context
import android.os.Build
import android.os.VibrationEffect
import android.os.Vibrator
import android.os.VibratorManager

/**
 * The haptic feedback of the android implementation: what haptics.android.flet's externs call through the JNI glue
 * Froglet generates. The glue calls static methods, hence @JvmStatic.
 */
object FrogletHaptics {
    /** The application's context, set by the host when the application starts. */
    @JvmStatic
    lateinit var context: Context

    private fun vibrator(): Vibrator? =
        if (Build.VERSION.SDK_INT >= 31) {
            (context.getSystemService(Context.VIBRATOR_MANAGER_SERVICE) as VibratorManager?)?.defaultVibrator
        } else {
            @Suppress("DEPRECATION")
            context.getSystemService(Context.VIBRATOR_SERVICE) as Vibrator?
        }

    @JvmStatic
    fun isAvailable(): Boolean = vibrator()?.hasVibrator() == true

    @JvmStatic
    fun vibrate(milliseconds: Int): Boolean {
        val vibrator = vibrator() ?: return false
        if (!vibrator.hasVibrator() || milliseconds <= 0) return false
        vibrator.vibrate(VibrationEffect.createOneShot(milliseconds.toLong(), VibrationEffect.DEFAULT_AMPLITUDE))
        return true
    }
}
